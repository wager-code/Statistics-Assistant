#include "ReceiverApi.h"
#include "LayoutReader.h"
#include "NativeProfile.h"
#include <cstdio>
#include <cstring>
#include <cstdlib>

namespace {
    LONG originalCalls=0;
    __declspec(noinline) uint64_t __fastcall FixtureDispatch(int64_t,int64_t*,unsigned char a,char b) {
        InterlockedIncrement(&originalCalls); return 0x1234567800000000ULL | static_cast<unsigned char>(a ^ b);
    }
    int checks=0;
    void Check(bool condition,const char* name) {
        if (!condition) { printf("FAIL %s\n",name); fflush(stdout); ExitProcess(1); } checks++;
    }
    struct StringRep { union { char in[16]; const char* heap; }; uint64_t length,capacity; };
    struct Arena { uintptr_t vtable; StringRep* representation; };
    struct Item {
        alignas(8) uint8_t bytes[0x78]{};
        StringRep roomString{},bodyString{}; Arena roomArena{},bodyArena{};
        Item(const char* room,const char* body,uint32_t type=1) {
            *reinterpret_cast<uintptr_t*>(bytes)=0x183df408;
            *reinterpret_cast<uint32_t*>(bytes+0x14)=type;
            *reinterpret_cast<uint32_t*>(bytes+0x6c)=0x1a;
            roomString.heap=room; roomString.length=strlen(room); roomString.capacity=4096;
            bodyString.heap=body; bodyString.length=strlen(body); bodyString.capacity=4096;
            roomArena={0x182643a8,&roomString}; bodyArena={0x182643a8,&bodyString};
            *reinterpret_cast<uintptr_t*>(bytes+8)=reinterpret_cast<uintptr_t>(&roomArena);
            *reinterpret_cast<uintptr_t*>(bytes+0x20)=reinterpret_cast<uintptr_t>(&bodyArena);
        }
        void Vector(uintptr_t* out) { out[0]=reinterpret_cast<uintptr_t>(bytes); out[1]=out[0]+0x78; }
    };
}
int wmain(int argc,wchar_t** argv) {
    if (argc!=2 && argc!=3) return 2;
    HMODULE dll=LoadLibraryW(argv[1]); Check(dll!=nullptr,"own receiver DLL loads");
    auto state=reinterpret_cast<ReceiverSnapshot*>(GetProcAddress(dll,"ReceiverState"));
    using Action=DWORD(WINAPI*)(void*);
    auto attach=reinterpret_cast<Action>(GetProcAddress(dll,"ReceiverAttachSynthetic"));
    auto pause=reinterpret_cast<Action>(GetProcAddress(dll,"ReceiverPause"));
    auto resume=reinterpret_cast<Action>(GetProcAddress(dll,"ReceiverResume"));
    auto stop=reinterpret_cast<Action>(GetProcAddress(dll,"ReceiverStop"));
    auto start=reinterpret_cast<Action>(GetProcAddress(dll,"ReceiverStart"));
    Check(state&&attach&&pause&&resume&&stop&&start,"required exports exist");
    Check(start(nullptr)==ERROR_REVISION_MISMATCH,"unverified real-client ABI refuses attachment");
    auto preview=reinterpret_cast<Action>(GetProcAddress(dll,"ReceiverStartTargetPreview"));
    Check(preview!=nullptr,"target preview export exists separately from general receiving");
    state->config.reserved=profile::PreviewConsent;strcpy_s(state->config.targetRoom,"other@chatroom");
    Check(preview(nullptr)==ERROR_REVISION_MISMATCH,"preview rejects any unbound group before client inspection");
    strcpy_s(state->config.targetRoom,profile::PreviewRoom);
    Check(preview(nullptr)==ERROR_ACCESS_DENIED,"preview never attaches a real-client path in synthetic host");
    state->config={ReceiverMagic,1,GetCurrentProcessId(),GetCurrentProcessId(),3,1,1,0,{}};
    strcpy_s(state->config.targetRoom,"synthetic@chatroom");
    uint8_t entry[16]{}; memcpy(entry,reinterpret_cast<void*>(&FixtureDispatch),sizeof(entry));
    Check(attach(reinterpret_cast<void*>(&FixtureDispatch))==0,"MinHook installs only in synthetic host");
    Check(state->reserved==1,"synthetic origin remains explicit");
    Item expected("synthetic@chatroom","07.19各20米"),other("other@chatroom","SYNTHETIC_PRIVATE");
    uintptr_t vector[2]{}; expected.Vector(vector);
    // An opaque volatile function pointer preserves ABI arguments that the fixture's own body does not use.
    using FixtureFn=uint64_t(__fastcall*)(int64_t,int64_t*,unsigned char,char);
    FixtureFn volatile dispatch=&FixtureDispatch;
    auto invoke=[&dispatch](uintptr_t* value) { return dispatch(0,reinterpret_cast<int64_t*>(value),0x35,0x16); };
    Check(invoke(vector)==(0x1234567800000000ULL|(0x35^0x16)),"original full-width return and arguments preserved");
    printf("SYNTHETIC first call: calls=%llu items=%llu vtable=%llu routes=%llu body=%llu invalid=%llu\n",state->calls,state->items,state->vtableMatches,state->routeReads,state->bodyReadAttempts,state->invalid);fflush(stdout);
    Check(state->published==1 && state->bodyReadAttempts==1,"target body captured once");
    Check(strcmp(state->slots[0].raw,"07.19各20米")==0,"UTF8 raw text unchanged");
    other.Vector(vector); *reinterpret_cast<uintptr_t*>(other.bytes+0x20)=1; invoke(vector);
    Check(state->published==1 && state->bodyReadAttempts==1,"unrelated invalid body pointer never accessed");
    Item image("synthetic@chatroom","synthetic image",3); image.Vector(vector); invoke(vector);
    Check(state->bodyReadAttempts==1,"nontext body not accessed");
    expected.Vector(vector); pause(nullptr); invoke(vector);
    Check(state->published==1,"paused observer does not capture");
    resume(nullptr); invoke(vector);
    Check(state->published==2 && strcmp(state->slots[1].raw,state->slots[0].raw)==0,"same-content independent receipt retained");
    for(int i=0;i<40;i++) invoke(vector);
    Check(state->published==42 && state->slots[(42-1)%ReceiverSlots].sequence==42,"bounded ring wraps without torn slot publication");
    Item ordinary("synthetic@chatroom","今天稍后再说"),outOfRange("synthetic@chatroom","50/20");
    ordinary.Vector(vector);invoke(vector);outOfRange.Vector(vector);invoke(vector);
    Check(state->published==44,"ordinary and out-of-range text retained for review");
    if(argc==3) {
        HANDLE output=CreateFileW(argv[2],GENERIC_WRITE,0,nullptr,CREATE_NEW,FILE_ATTRIBUTE_NORMAL,nullptr);
        Check(output!=INVALID_HANDLE_VALUE,"synthetic snapshot uses a new file");
        DWORD written=0; bool saved=WriteFile(output,state,sizeof(*state),&written,nullptr)!=0; CloseHandle(output);
        Check(saved&&written==sizeof(*state),"synthetic snapshot complete");
    }
    int addedCalls=0;auto extra=[&](uintptr_t* value){addedCalls++;return invoke(value);};
    auto apply=reinterpret_cast<Action>(GetProcAddress(dll,"ReceiverApplyGroups"));
    auto request=reinterpret_cast<ReceiverGroupSelection*>(GetProcAddress(dll,"ReceiverGroupRequest"));
    auto metadata=reinterpret_cast<ReceiverMessageMetadata*>(GetProcAddress(dll,"ReceiverMessageMeta"));
    auto liveStats=reinterpret_cast<ReceiverLiveStats*>(GetProcAddress(dll,"ReceiverLiveStatistics"));
    Check(apply&&request&&metadata&&liveStats,"selected-group metadata exports");
    state->config.mode=4;state->config.heartbeat=1;request->magic=ReceiverMagic;request->abi=1;request->count=1;request->revision=1;
    memcpy(request->session,state->config.session,16);strcpy_s(request->groups[0].room,"synthetic@chatroom");request->groups[0].epoch=7;request->groups[0].sinceUnix=100;
    Check(apply(nullptr)==0,"selected group apply");
    expected.Vector(vector);*reinterpret_cast<uint32_t*>(expected.bytes+0x6c)|=0x900;*reinterpret_cast<uint32_t*>(expected.bytes+0x48)=200;*reinterpret_cast<uint64_t*>(expected.bytes+0x50)=123456789;
    auto savedBody=*reinterpret_cast<uintptr_t*>(expected.bytes+0x20);*reinterpret_cast<uintptr_t*>(expected.bytes+0x20)=1;auto bodyBefore=state->bodyReadAttempts;
    extra(vector);Check(state->published==45&&metadata[12].serverId==123456789&&metadata[12].sentUnix==200&&metadata[12].grantEpoch==7&&state->slots[12].rawLength==0&&state->bodyReadAttempts==bodyBefore,"identity-only validates fields without touching bad body pointer");
    *reinterpret_cast<uint32_t*>(expected.bytes+0x48)=50;extra(vector);Check(state->published==45&&liveStats->historical==1,"pre-start history excluded before body access");
    *reinterpret_cast<uint32_t*>(expected.bytes+0x48)=200;*reinterpret_cast<uint32_t*>(expected.bytes+0x6c)&=~0x900U;extra(vector);Check(state->published==45&&liveStats->missingIdentity==1,"missing identity fails closed");
    *reinterpret_cast<uint32_t*>(expected.bytes+0x6c)|=0x900;request->count=0;Check(apply(nullptr)==0,"all groups closed atomically");extra(vector);Check(state->published==45&&liveStats->notSelected==1,"disabled group never reads body");
    request->count=1;request->groups[0].epoch=8;Check(apply(nullptr)==0,"resume group with new authorization epoch");
    *reinterpret_cast<uint32_t*>(expected.bytes+0x48)=0xffffffffU;extra(vector);Check(state->published==45&&liveStats->clockRejected==1,"future clock rejected");
    *reinterpret_cast<uint32_t*>(expected.bytes+0x48)=200;state->config.heartbeat=0;*reinterpret_cast<uintptr_t*>(expected.bytes+0x20)=savedBody;extra(vector);
    Check(state->published==46&&state->slots[13].epoch==8&&state->bodyReadAttempts==bodyBefore+1,"body enabled only after selected group and metadata checks");
    Item peer("wxid_synthetic_peer","SYNTHETIC PRIVATE TEXT"),unselectedPeer("wxid_other_peer","not authorized");
    request->count=1;strcpy_s(request->groups[0].room,"wxid_synthetic_peer");request->groups[0].reserved=1;request->groups[0].epoch=9;
    Check(apply(nullptr)!=0,"ABI1 cannot silently authorize a private peer");request->abi=2;Check(apply(nullptr)==0,"ABI2 synthetic exact private whitelist applied");
    *reinterpret_cast<uint32_t*>(peer.bytes+0x6c)|=0x900;*reinterpret_cast<uint32_t*>(peer.bytes+0x48)=200;*reinterpret_cast<uint64_t*>(peer.bytes+0x50)=987654321;peer.Vector(vector);extra(vector);
    Check(state->published==47&&state->slots[14].epoch==9&&strcmp(state->slots[14].room,"wxid_synthetic_peer")==0&&strcmp(state->slots[14].raw,"SYNTHETIC PRIVATE TEXT")==0,"synthetic private ID and unchanged body stay paired");
    auto privateReads=state->bodyReadAttempts;unselectedPeer.Vector(vector);*reinterpret_cast<uintptr_t*>(unselectedPeer.bytes+0x20)=1;extra(vector);Check(state->published==47&&state->bodyReadAttempts==privateReads,"unselected private body pointer never accessed");
    expected.Vector(vector);extra(vector);Check(state->published==47&&state->bodyReadAttempts==privateReads,"private selection never grants any group body");
    request->count=0;Check(apply(nullptr)==0,"private whitelist can be atomically closed");peer.Vector(vector);extra(vector);Check(state->published==47&&state->bodyReadAttempts==privateReads,"closed private peer rejects subsequent body reads");
    request->count=65;Check(apply(nullptr)!=0,"invalid oversized group policy rejected");
    const uint64_t beforeStop=state->calls;
    using Arm=HANDLE(WINAPI*)(HANDLE);
    auto arm=reinterpret_cast<Arm>(GetProcAddress(dll,"ReceiverArmSyntheticWatchdog"));
    HANDLE lostHost=CreateEventW(nullptr,TRUE,FALSE,nullptr);HANDLE watcher=arm?arm(lostHost):nullptr;
    Check(watcher!=nullptr,"synthetic loss-of-host watcher starts");
    SetEvent(lostHost);Check(WaitForSingleObject(watcher,3000)==WAIT_OBJECT_0&&state->originalRestored==1,"loss-of-host signal restores hook without host stop call");
    CloseHandle(watcher); // WatchHost owns/closes lostHost.
    Check(stop(nullptr)==0 && state->originalRestored==1 && state->stopTimedOut==0,"stop restores entry and drains handler");
    Check(memcmp(entry,reinterpret_cast<void*>(&FixtureDispatch),sizeof(entry))==0,"original machine bytes restored");
    invoke(vector); Check(state->calls==beforeStop,"stopped hook no longer observes calls");
    Check(state->slots[0].raw[0]==0 && state->config.consent==0,"revoke clears captured text and consent");
    Check(originalCalls==48+addedCalls,"all original calls reach original function");
    Check(FreeLibrary(dll)!=0,"own synthetic DLL unloads after restored hook");
    printf("PASS %d native synthetic checks. Windows SDK headers/libs + real MinHook install/restore exercised; no WeChat access.\n",checks);
    return 0;
}
