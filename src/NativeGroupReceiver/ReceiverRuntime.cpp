#include "ReceiverApi.h"
#include "LayoutReader.h"
#include "NativeProfile.h"
#include "MinHook.h"
#include <cstring>
#include <cwchar>
#include <winver.h>
#include <new>
#include <cstddef>

extern "C" __declspec(dllexport) ReceiverSnapshot ReceiverState{};
extern "C" __declspec(dllexport) ReceiverGroupSelection ReceiverGroupRequest{};
extern "C" __declspec(dllexport) ReceiverMessageMetadata ReceiverMessageMeta[ReceiverSlots]{};
extern "C" __declspec(dllexport) ReceiverLiveStats ReceiverLiveStatistics{};
ReceiverGroupSelection ReceiverActiveGroups{};
extern "C" void* ReceiverOriginal=nullptr;
extern "C" void ReceiverTrampoline();
namespace {
    SRWLOCK writer = SRWLOCK_INIT;
    SRWLOCK lifecycle = SRWLOCK_INIT;
    void* target = nullptr;
    receiver::Layout layout{};
    bool installed = false;
    uint8_t originalBytes[21]{};

}
extern "C" void ReceiverObserve(int64_t,int64_t* vector,uint64_t,uint64_t) noexcept {
        InterlockedIncrement64(reinterpret_cast<volatile LONG64*>(&ReceiverState.active));
        InterlockedIncrement64(reinterpret_cast<volatile LONG64*>(&ReceiverState.calls));
        receiver::ObserveVector(layout, vector, ReceiverState, writer);
        InterlockedDecrement64(reinterpret_cast<volatile LONG64*>(&ReceiverState.active));
}
namespace {
    bool IsLab() {
        wchar_t path[32768]{}; GetModuleFileNameW(nullptr,path,32768);
        const auto filename = wcsrchr(path,L'\\');
        return _wcsicmp(filename ? filename+1 : path,L"NativeReceiverLab.exe") == 0;
    }
    DWORD Attach(void* address, const receiver::Layout& source, bool synthetic) {
        if (!address || ReceiverState.config.magic != ReceiverMagic || ReceiverState.config.abi != 1 ||
            ReceiverState.config.targetPid != GetCurrentProcessId() || ReceiverState.config.consent != 1) return ERROR_INVALID_PARAMETER;
        if (ReceiverState.config.mode < 1 || ReceiverState.config.mode > 4 ||
            (ReceiverState.config.mode == 3 && !receiver::ValidRoom(ReceiverState.config.targetRoom))) return ERROR_INVALID_PARAMETER;
        MEMORY_BASIC_INFORMATION info{};
        if (!VirtualQuery(address,&info,sizeof(info)) || info.State != MEM_COMMIT ||
            (info.Protect & (PAGE_GUARD|PAGE_NOACCESS)) || !(info.Protect & (PAGE_EXECUTE|PAGE_EXECUTE_READ|PAGE_EXECUTE_READWRITE|PAGE_EXECUTE_WRITECOPY))) return ERROR_BAD_EXE_FORMAT;
        if(installed){
            if(target!=address||!ReceiverState.originalRestored||ReceiverState.stopTimedOut||ReceiverState.active||memcmp(static_cast<const uint8_t*>(address)-5,originalBytes,21))return ERROR_BUSY;
            AcquireSRWLockExclusive(&writer);
            // Keep active atomic intact: a delayed old trampoline remains valid and may still retire.
            SecureZeroMemory(&ReceiverState.calls,offsetof(ReceiverSnapshot,active)-offsetof(ReceiverSnapshot,calls));
            SecureZeroMemory(ReceiverState.slots,sizeof(ReceiverState.slots));SecureZeroMemory(ReceiverState.routes,sizeof(ReceiverState.routes));
            SecureZeroMemory(ReceiverMessageMeta,sizeof(ReceiverMessageMeta));SecureZeroMemory(&ReceiverLiveStatistics,sizeof(ReceiverLiveStatistics));
            ReceiverState.originalRestored=ReceiverState.stopTimedOut=ReceiverState.error=0;
            ReleaseSRWLockExclusive(&writer);
            if(MH_EnableHook(address)!=MH_OK)return ERROR_INVALID_FUNCTION;
            ReceiverState.status=static_cast<uint32_t>(ReceiverStatus::Running);return 0;
        }
        target = address; layout = source;
        __try { memcpy(originalBytes,static_cast<const uint8_t*>(address)-5,sizeof(originalBytes)); }
        __except(EXCEPTION_EXECUTE_HANDLER) { return ERROR_BAD_EXE_FORMAT; }
        const auto init = MH_Initialize();
        if (init != MH_OK && init != MH_ERROR_ALREADY_INITIALIZED) return ERROR_INVALID_FUNCTION;
        if (MH_CreateHook(address,reinterpret_cast<void*>(&ReceiverTrampoline),&ReceiverOriginal) != MH_OK) return ERROR_INVALID_FUNCTION;
        if (MH_EnableHook(address) != MH_OK) { MH_RemoveHook(address); ReceiverOriginal=nullptr; return ERROR_INVALID_FUNCTION; }
        installed = true;
        ReceiverState.magic=ReceiverMagic; ReceiverState.abi=1; ReceiverState.error=0;
        ReceiverState.status=static_cast<uint32_t>(ReceiverStatus::Running);
        ReceiverState.reserved = synthetic ? 1 : 0;
        return ERROR_SUCCESS;
    }
    bool VersionAndBoundary(HMODULE& image,void*& entry) {
        wchar_t exe[32768]{};GetModuleFileNameW(nullptr,exe,32768);
        const auto filename=wcsrchr(exe,L'\\');
        if(_wcsicmp(filename?filename+1:exe,L"Weixin.exe")!=0) return false;
        image=GetModuleHandleW(L"Weixin.dll");if(!image) return false;
        wchar_t path[32768]{};GetModuleFileNameW(image,path,32768);
        DWORD ignored=0;DWORD size=GetFileVersionInfoSizeW(path,&ignored);if(!size||size>65536) return false;
        uint8_t version[65536]{};VS_FIXEDFILEINFO* info=nullptr;UINT bytes=0;
        if(!GetFileVersionInfoW(path,0,size,version)||!VerQueryValueW(version,L"\\",reinterpret_cast<void**>(&info),&bytes)||bytes<sizeof(*info)) return false;
        if(HIWORD(info->dwFileVersionMS)!=4||LOWORD(info->dwFileVersionMS)!=1||HIWORD(info->dwFileVersionLS)!=10||LOWORD(info->dwFileVersionLS)!=27) return false;
        entry=reinterpret_cast<uint8_t*>(image)+profile::ReceiveRva;
        DWORD64 unwindBase=0;const auto function=RtlLookupFunctionEntry(reinterpret_cast<DWORD64>(entry),&unwindBase,nullptr);
        return function&&unwindBase==reinterpret_cast<DWORD64>(image)&&function->BeginAddress==profile::ReceiveRva;
    }
    struct WatchContext {HANDLE host;DWORD timeout;uint8_t session[16];};
    DWORD WINAPI WatchHost(void* argument) {
        auto context=static_cast<WatchContext*>(argument);
        WaitForSingleObject(context->host,context->timeout);CloseHandle(context->host);ReceiverStop(context->session);delete context;return 0;
    }
    HANDLE StartWatch(HANDLE host,DWORD timeout){auto context=new(std::nothrow) WatchContext{host,timeout,{}};if(!context)return nullptr;memcpy(context->session,ReceiverState.config.session,16);HANDLE thread=CreateThread(nullptr,0,WatchHost,context,0,nullptr);if(!thread)delete context;return thread;}
    DWORD ApplyGroupsLocked(){
        const auto& request=ReceiverGroupRequest;
        if(request.magic!=ReceiverMagic||(request.abi!=1&&request.abi!=2)||request.count>64||memcmp(request.session,ReceiverState.config.session,16))return ERROR_INVALID_PARAMETER;
        for(uint32_t i=0;i<request.count;i++){const auto& row=request.groups[i];if(row.reserved>1||(row.reserved&&request.abi!=2)||(row.reserved?!receiver::ValidPeer(row.room):!receiver::ValidRoom(row.room))||!row.epoch||!row.sinceUnix)return ERROR_INVALID_PARAMETER;if(row.reserved&&!IsLab()&&!profile::PrivateClientAbiVerified)return ERROR_NOT_SUPPORTED;for(uint32_t j=0;j<i;j++)if(strcmp(row.room,request.groups[j].room)==0)return ERROR_INVALID_PARAMETER;}
        AcquireSRWLockExclusive(&writer);ReceiverActiveGroups=request;ReleaseSRWLockExclusive(&writer);return 0;
    }
    DWORD StartReal(ReceiverMode mode,bool preview=false) {
        if(mode==ReceiverMode::TargetText&&!profile::RealClientAbiVerified) {
            // A narrowly scoped experiment after actual route/recovery proof; general receiving stays blocked.
            if(!preview||!profile::ControlledRoutingObserved||ReceiverState.config.reserved!=profile::PreviewConsent||
                strcmp(ReceiverState.config.targetRoom,profile::PreviewRoom)!=0) return ERROR_REVISION_MISMATCH;
        }
        if(IsLab()) return ERROR_ACCESS_DENIED;
        if(ReceiverState.config.mode!=static_cast<uint32_t>(mode)) return ERROR_INVALID_PARAMETER;
        if(mode==ReceiverMode::SelectedGroups&&(!profile::ControlledRoutingObserved||ReceiverState.config.reserved!=profile::GroupMonitorConsent))return ERROR_ACCESS_DENIED;
        HMODULE image{};void* address{};if(!VersionAndBoundary(image,address)) return ERROR_REVISION_MISMATCH;
        HANDLE host=OpenProcess(SYNCHRONIZE,FALSE,ReceiverState.config.hostPid);if(!host) return ERROR_INVALID_PARAMETER;
        AcquireSRWLockExclusive(&lifecycle);
        if(mode==ReceiverMode::SelectedGroups){DWORD error=ApplyGroupsLocked();if(error){CloseHandle(host);ReleaseSRWLockExclusive(&lifecycle);return error;}}
        const receiver::Layout real{reinterpret_cast<uintptr_t>(image),profile::ItemVtableRva,profile::StringVtableRva};
        const auto result=Attach(address,real,false);
        if(result==ERROR_SUCCESS) {
            // Never unload live observer code/trampoline into an in-flight call. Natural client exit releases it.
            HMODULE self{};GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_PIN,reinterpret_cast<LPCWSTR>(&ReceiverStartCounts),&self);
            HANDLE watcher=StartWatch(host,mode==ReceiverMode::SelectedGroups?INFINITE:120000);
            if(watcher) CloseHandle(watcher);
            else { CloseHandle(host);ReleaseSRWLockExclusive(&lifecycle);ReceiverStop(nullptr);return ERROR_NOT_ENOUGH_MEMORY; }
        } else CloseHandle(host);
        ReleaseSRWLockExclusive(&lifecycle);return result;
    }
}
extern "C" DWORD WINAPI ReceiverStart(void*) {
    // Refuse the real client until its exact binary/ABI and safe recovery are actually verified.
    // No guessed cross-version hook is installed by this entry point.
    DWORD error=StartReal(ReceiverMode::TargetText);
    if(error) { ReceiverState.error=error;ReceiverState.status=static_cast<uint32_t>(ReceiverStatus::Failed); }
    return error;
}
extern "C" DWORD WINAPI ReceiverStartCounts(void*) { return StartReal(ReceiverMode::CountOnly); }
extern "C" DWORD WINAPI ReceiverStartRouting(void*) { return StartReal(ReceiverMode::RouteMetadata); }
extern "C" DWORD WINAPI ReceiverStartTargetPreview(void*) { return StartReal(ReceiverMode::TargetText,true); }
extern "C" DWORD WINAPI ReceiverStartSelectedGroups(void*){return StartReal(ReceiverMode::SelectedGroups);}
extern "C" DWORD WINAPI ReceiverApplyGroups(void*){AcquireSRWLockExclusive(&lifecycle);DWORD result=ReceiverState.config.mode==4&&ReceiverState.config.consent==1?ApplyGroupsLocked():ERROR_ACCESS_DENIED;ReleaseSRWLockExclusive(&lifecycle);return result;}
extern "C" __declspec(dllexport) DWORD WINAPI ReceiverAttachSynthetic(void* address) {
    if (!IsLab()) return ERROR_ACCESS_DENIED;
    HMODULE owner{};
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        reinterpret_cast<LPCWSTR>(address),&owner) || owner != GetModuleHandleW(nullptr)) return ERROR_ACCESS_DENIED;
    AcquireSRWLockExclusive(&lifecycle);
    const receiver::Layout synthetic{0x10000000,profile::ItemVtableRva,profile::StringVtableRva};
    const auto error=Attach(address,synthetic,true);
    ReleaseSRWLockExclusive(&lifecycle);
    return error;
}
extern "C" __declspec(dllexport) HANDLE WINAPI ReceiverArmSyntheticWatchdog(HANDLE signal) {
    if(!IsLab()||ReceiverState.reserved!=1||!signal) return nullptr;
    return StartWatch(signal,120000);
}
extern "C" DWORD WINAPI ReceiverPause(void*) {
    AcquireSRWLockExclusive(&writer);
    if (ReceiverState.status == static_cast<uint32_t>(ReceiverStatus::Running)) ReceiverState.status=static_cast<uint32_t>(ReceiverStatus::Paused);
    ReleaseSRWLockExclusive(&writer);
    return ERROR_SUCCESS;
}
extern "C" DWORD WINAPI ReceiverResume(void*) {
    AcquireSRWLockExclusive(&writer);
    if (installed && ReceiverState.config.consent==1 && ReceiverState.status==static_cast<uint32_t>(ReceiverStatus::Paused)) ReceiverState.status=static_cast<uint32_t>(ReceiverStatus::Running);
    ReleaseSRWLockExclusive(&writer);
    return ERROR_SUCCESS;
}
extern "C" DWORD WINAPI ReceiverStop(void* expected) {
    AcquireSRWLockExclusive(&lifecycle);
    if(expected&&memcmp(expected,ReceiverState.config.session,16)){ReleaseSRWLockExclusive(&lifecycle);return ERROR_REVISION_MISMATCH;}
    AcquireSRWLockExclusive(&writer);
    ReceiverState.config.consent=0; ReceiverState.config.epoch++;
    ReceiverState.status=static_cast<uint32_t>(ReceiverStatus::Stopped);
    SecureZeroMemory(ReceiverState.slots,sizeof(ReceiverState.slots));
    ReleaseSRWLockExclusive(&writer);
    DWORD error=ERROR_SUCCESS;
    if (installed && ReceiverState.originalRestored==0) {
        if (MH_DisableHook(target)!=MH_OK) error=ERROR_INVALID_FUNCTION;
        const auto until=GetTickCount64()+2000;
        while (InterlockedCompareExchange64(reinterpret_cast<volatile LONG64*>(&ReceiverState.active),0,0)!=0 && GetTickCount64()<until) Sleep(1);
        ReceiverState.stopTimedOut=ReceiverState.active ? 1 : 0;
        ReceiverState.originalRestored=memcmp(static_cast<const uint8_t*>(target)-5,originalBytes,sizeof(originalBytes))==0;
        // Leave the trampoline/module allocated if a call is still active. Never race code unloading.
        if (!error && !ReceiverState.stopTimedOut && ReceiverState.originalRestored && ReceiverState.reserved==1) {
            if (MH_RemoveHook(target)!=MH_OK) error=ERROR_INVALID_FUNCTION;
            else { installed=false; ReceiverOriginal=nullptr; target=nullptr; }
        }
    }
    ReceiverState.error=error;
    ReleaseSRWLockExclusive(&lifecycle);
    return error;
}
BOOL WINAPI DllMain(HINSTANCE,DWORD,LPVOID) {
    // /MT uses the static CRT, which requires normal DLL thread notifications.
    return TRUE;
}
