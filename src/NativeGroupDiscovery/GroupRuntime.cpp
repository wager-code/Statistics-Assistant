#include "GroupApi.h"
#include "MinHook.h"
#include <cstring>
#include <cwchar>

extern "C" __declspec(dllexport) GroupSnapshot GroupState{};
extern "C" void* GroupOriginal=nullptr;
extern "C" void GroupTrampoline();
namespace {
 SRWLOCK writer=SRWLOCK_INIT,lifecycle=SRWLOCK_INIT;void* target=nullptr;bool installed=false;uint8_t original[21]{};
#ifdef GROUP_PARSER_SOURCE
 // 4.1.10.27's contact-cache insertion receives a node whose value is at +8.
 // The complete record is an INPUT: observe before the insertion can consume
 // the node. Do not issue SQL or call the contact loader.
 constexpr uintptr_t ContactRva=0x26d0db0;
#elif defined(GROUP_PIPELINE_SOURCE)
 constexpr uintptr_t ContactRva=0xccd320;
#elif defined(GROUP_SESSION_SOURCE)
 constexpr uintptr_t ContactRva=0x2cf90a0;
#elif defined(GROUP_UI_SOURCE)
 constexpr uintptr_t ContactRva=0x26ac5a0;
#else
 constexpr uintptr_t ContactRva=0x2cec8b0;
#endif
 // Independent implementation of bounded group-only metadata observation. Factual reference:
 // mosheng20205/WechatHook4.1.10.27 @713ec7d..., contact vector stride1080, ID+8, name+216.
 bool Room(const char* id) {size_t n=strnlen_s(id,256);if(n<=9||n>=256||strcmp(id+n-9,"@chatroom"))return false;
  for(size_t i=0;i<n-9;i++){char c=id[i];if(!((c>='0'&&c<='9')||(c>='a'&&c<='z')||(c>='A'&&c<='Z')||c=='_'||c=='-'))return false;}return true;}
 bool StringAt(uintptr_t object,char* out,size_t capacity) {
  __try {uint64_t n=*reinterpret_cast<const uint64_t*>(object+16),cap=*reinterpret_cast<const uint64_t*>(object+24);
   if(!n||n>=capacity||cap<n||cap>0x100000)return false;
   const char* data=cap>=16?*reinterpret_cast<const char* const*>(object):reinterpret_cast<const char*>(object);
   if(!data)return false;memcpy(out,data,static_cast<size_t>(n));out[n]=0;
   return !memchr(out,0,static_cast<size_t>(n))&&MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,out,static_cast<int>(n),nullptr,0)>0;
  }__except(EXCEPTION_EXECUTE_HANDLER){return false;}
 }
 void Save(const char* id,const char* name) {
  for(size_t i=0;i<GroupLimit;i++) {auto& row=GroupState.rows[i];if(!row.room[0]||strcmp(row.room,id)==0){
   bool fresh=!row.room[0];if(!fresh&&strcmp(row.name,name)==0)return;
   InterlockedIncrement64(reinterpret_cast<volatile LONG64*>(&row.revision));strcpy_s(row.room,id);strcpy_s(row.name,name);
   MemoryBarrier();InterlockedIncrement64(reinterpret_cast<volatile LONG64*>(&row.revision));if(fresh)GroupState.groups++;return;
  }}GroupState.truncated=1;
 }
 bool IsLab(){wchar_t path[32768]{};GetModuleFileNameW(nullptr,path,32768);const auto file=wcsrchr(path,L'\\');return _wcsicmp(file?file+1:path,L"GroupDiscoveryLab.exe")==0;}
 DWORD Attach(void* address,bool synthetic) {
  if(!address||GroupState.config.magic!=GroupMagic||GroupState.config.abi!=1||GroupState.config.consent!=1||GroupState.config.targetPid!=GetCurrentProcessId())return ERROR_INVALID_PARAMETER;
#ifdef GROUP_SESSION_SOURCE
  if(!GroupState.config.epoch)return ERROR_INVALID_PARAMETER;
  if(installed&&(target!=address||!GroupState.restored||GroupState.stopTimeout||GroupState.active))return ERROR_BUSY;
  if(!installed){
#else
  if(installed)return ERROR_INVALID_PARAMETER;
#endif
  __try {memcpy(original,static_cast<const uint8_t*>(address)-5,21);}__except(EXCEPTION_EXECUTE_HANDLER){return ERROR_BAD_EXE_FORMAT;}
  if(MH_Initialize()!=MH_OK)return ERROR_INVALID_FUNCTION;
  if(MH_CreateHook(address,reinterpret_cast<void*>(&GroupTrampoline),&GroupOriginal)!=MH_OK)return ERROR_INVALID_FUNCTION;
#ifdef GROUP_SESSION_SOURCE
  target=address;installed=true;
  }
  // A refresh is a new observation, never a replay of a prior login's rows.
  memset(GroupState.rows,0,sizeof(GroupState.rows));GroupState.calls=GroupState.records=GroupState.groups=GroupState.invalid=GroupState.dropped=GroupState.active=0;
  GroupState.error=GroupState.restored=GroupState.stopTimeout=GroupState.truncated=0;
#endif
  if(MH_EnableHook(address)!=MH_OK){MH_RemoveHook(address);return ERROR_INVALID_FUNCTION;}
  target=address;installed=true;GroupState.magic=GroupMagic;GroupState.abi=1;GroupState.status=1;GroupState.synthetic=synthetic?1:0;return 0;
 }
 DWORD StopLocked(){
  AcquireSRWLockExclusive(&writer);GroupState.config.consent=0;GroupState.status=3;ReleaseSRWLockExclusive(&writer);
  DWORD error=0;if(installed&&!GroupState.restored){if(MH_DisableHook(target)!=MH_OK)error=ERROR_INVALID_FUNCTION;
   auto until=GetTickCount64()+2000;while(InterlockedCompareExchange64(reinterpret_cast<volatile LONG64*>(&GroupState.active),0,0)&&GetTickCount64()<until)Sleep(1);
   GroupState.stopTimeout=GroupState.active?1:0;GroupState.restored=memcmp(static_cast<const uint8_t*>(target)-5,original,21)==0;
#ifndef GROUP_SESSION_SOURCE
   if(!error&&GroupState.restored&&!GroupState.stopTimeout&&GroupState.synthetic){MH_RemoveHook(target);installed=false;GroupOriginal=nullptr;}
#endif
  }GroupState.error=error;return error;
 }
#ifdef GROUP_SESSION_SOURCE
 struct WatchOwner{HANDLE process;uint32_t pid,epoch;};
 DWORD WINAPI Watch(void* context){auto owner=static_cast<WatchOwner*>(context);WaitForSingleObject(owner->process,120000);CloseHandle(owner->process);AcquireSRWLockExclusive(&lifecycle);if(GroupState.config.hostPid==owner->pid&&GroupState.config.epoch==owner->epoch)StopLocked();ReleaseSRWLockExclusive(&lifecycle);HeapFree(GetProcessHeap(),0,owner);return 0;}
#else
 DWORD WINAPI Watch(void* host){WaitForSingleObject(host,120000);CloseHandle(host);GroupStop(nullptr);return 0;}
#endif
}
extern "C" void GroupObserve(uint64_t first,uint64_t second,const uintptr_t* third,uint64_t) noexcept {
#ifdef GROUP_PARSER_SOURCE
 const uintptr_t parsedAddress=reinterpret_cast<uintptr_t>(third)+8;
 const uintptr_t single[2]={parsedAddress,parsedAddress+1080};const uintptr_t* vector=single;
 constexpr uintptr_t stride=1080,idOffset=8,maxRows=1;(void)first;(void)second;
#elif defined(GROUP_SESSION_SOURCE)
 const uintptr_t* vector=reinterpret_cast<const uintptr_t*>(first+56);(void)second;(void)third;
 constexpr uintptr_t stride=32,idOffset=0,maxRows=16384;
#elif defined(GROUP_UI_SOURCE) || defined(GROUP_PIPELINE_SOURCE)
 const uintptr_t* vector=reinterpret_cast<const uintptr_t*>(second);(void)third;
 constexpr uintptr_t stride=1080,idOffset=8,maxRows=4096;(void)first;
#else
 const uintptr_t* vector=third;(void)second;
 constexpr uintptr_t stride=1080,idOffset=8,maxRows=4096;(void)first;
#endif
 InterlockedIncrement64(reinterpret_cast<volatile LONG64*>(&GroupState.active));InterlockedIncrement64(reinterpret_cast<volatile LONG64*>(&GroupState.calls));
 if(!TryAcquireSRWLockExclusive(&writer)){InterlockedIncrement64(reinterpret_cast<volatile LONG64*>(&GroupState.dropped));InterlockedDecrement64(reinterpret_cast<volatile LONG64*>(&GroupState.active));return;}
 __try {
  if(GroupState.status!=1||GroupState.config.consent!=1)__leave;
  uintptr_t begin=vector[0],end=vector[1];if(!begin||end<begin||(end-begin)%stride||(end-begin)/stride>maxRows){GroupState.invalid++;__leave;}
  for(uintptr_t record=begin;record<end;record+=stride){GroupState.records++;char id[256]{};
   if(!StringAt(record+idOffset,id,sizeof(id))){GroupState.invalid++;continue;}
   // The ID is needed for type filtering. Never copy/display/store a friend's nickname or other fields.
   if(!Room(id))continue;char name[512]{};
#ifndef GROUP_SESSION_SOURCE
   if(!StringAt(record+216,name,sizeof(name)))name[0]=0;
#endif
   Save(id,name);
  }
 }__except(EXCEPTION_EXECUTE_HANDLER){GroupState.invalid++;}
 ReleaseSRWLockExclusive(&writer);InterlockedDecrement64(reinterpret_cast<volatile LONG64*>(&GroupState.active));
}
extern "C" DWORD WINAPI GroupStart(void*) {
 if(IsLab())return ERROR_ACCESS_DENIED;
#ifdef GROUP_PARSER_SOURCE
 if(GroupState.config.reserved0!=3)return ERROR_INVALID_PARAMETER;
#elif defined(GROUP_PIPELINE_SOURCE)
 if(GroupState.config.reserved0!=4)return ERROR_INVALID_PARAMETER;
#elif defined(GROUP_SESSION_SOURCE)
 if(GroupState.config.reserved0!=2)return ERROR_INVALID_PARAMETER;
#elif defined(GROUP_UI_SOURCE)
 if(GroupState.config.reserved0!=1)return ERROR_INVALID_PARAMETER;
#else
 if(GroupState.config.reserved0!=0)return ERROR_INVALID_PARAMETER;
#endif
 HMODULE image=GetModuleHandleW(L"Weixin.dll");if(!image)return ERROR_REVISION_MISMATCH;
 wchar_t exe[32768]{};GetModuleFileNameW(nullptr,exe,32768);const auto name=wcsrchr(exe,L'\\');if(_wcsicmp(name?name+1:exe,L"Weixin.exe"))return ERROR_ACCESS_DENIED;
 auto address=reinterpret_cast<uint8_t*>(image)+ContactRva;DWORD64 base=0;auto fn=RtlLookupFunctionEntry(reinterpret_cast<DWORD64>(address),&base,nullptr);
 if(!fn||base!=reinterpret_cast<DWORD64>(image)||fn->BeginAddress!=ContactRva)return ERROR_REVISION_MISMATCH;
 HANDLE host=OpenProcess(SYNCHRONIZE,FALSE,GroupState.config.hostPid);if(!host)return ERROR_INVALID_PARAMETER;
#ifdef GROUP_SESSION_SOURCE
 auto owner=static_cast<WatchOwner*>(HeapAlloc(GetProcessHeap(),HEAP_ZERO_MEMORY,sizeof(WatchOwner)));if(!owner){CloseHandle(host);return ERROR_OUTOFMEMORY;}owner->process=host;owner->pid=GroupState.config.hostPid;owner->epoch=GroupState.config.epoch;
#else
 auto owner=host;
#endif
 AcquireSRWLockExclusive(&lifecycle);DWORD error=Attach(address,false);
 if(!error){HMODULE self{};GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_PIN,reinterpret_cast<LPCWSTR>(&GroupStart),&self);
  HANDLE watcher=CreateThread(nullptr,0,Watch,owner,0,nullptr);if(watcher)CloseHandle(watcher);else{CloseHandle(host);
#ifdef GROUP_SESSION_SOURCE
   HeapFree(GetProcessHeap(),0,owner);
#endif
   StopLocked();ReleaseSRWLockExclusive(&lifecycle);return ERROR_NOT_ENOUGH_MEMORY;}}
 else {CloseHandle(host);
#ifdef GROUP_SESSION_SOURCE
  HeapFree(GetProcessHeap(),0,owner);
#endif
 }ReleaseSRWLockExclusive(&lifecycle);return error;
}
extern "C" __declspec(dllexport) DWORD WINAPI GroupAttachSynthetic(void* address) {
 if(!IsLab())return ERROR_ACCESS_DENIED;HMODULE owner{};
 if(!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,reinterpret_cast<LPCWSTR>(address),&owner)||owner!=GetModuleHandleW(nullptr))return ERROR_ACCESS_DENIED;
 AcquireSRWLockExclusive(&lifecycle);auto error=Attach(address,true);ReleaseSRWLockExclusive(&lifecycle);return error;
}
extern "C" DWORD WINAPI GroupStop(void*) {
 AcquireSRWLockExclusive(&lifecycle);auto error=StopLocked();ReleaseSRWLockExclusive(&lifecycle);return error;
}
BOOL WINAPI DllMain(HINSTANCE,DWORD,LPVOID){return TRUE;}
