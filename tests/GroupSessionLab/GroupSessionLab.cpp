#include "GroupApi.h"
#include <cstring>
#include <cstdio>
namespace {
 int count=0;void Check(bool ok,const char* label){if(!ok){printf("FAIL %s\n",label);ExitProcess(1);}count++;}
 __declspec(noinline) uint64_t __fastcall Dispatch(uint64_t,uint64_t,uint64_t,uint64_t){return 0x71839217AA000001ULL;}
 struct NativeString {union{char inlineBytes[16];const char* heap;};uint64_t length,capacity;void Set(const char* s){length=strlen(s);if(length<16){strcpy_s(inlineBytes,s);capacity=15;}else{heap=s;capacity=1024;}}};
}
int wmain(int argc,wchar_t** argv){if(argc!=2)return 2;HMODULE module=LoadLibraryW(argv[1]);Check(module!=nullptr,"session metadata DLL loads");
 using Action=DWORD(WINAPI*)(void*);auto state=reinterpret_cast<GroupSnapshot*>(GetProcAddress(module,"GroupState"));auto attach=reinterpret_cast<Action>(GetProcAddress(module,"GroupAttachSynthetic"));auto stop=reinterpret_cast<Action>(GetProcAddress(module,"GroupStop"));auto start=reinterpret_cast<Action>(GetProcAddress(module,"GroupStart"));
 Check(state&&attach&&stop&&start,"session exports");Check(start(nullptr)==ERROR_ACCESS_DENIED,"real startup never used by synthetic host");state->config={GroupMagic,1,GetCurrentProcessId(),GetCurrentProcessId(),1,1,2,0};
 uint8_t original[16]{};memcpy(original,reinterpret_cast<void*>(&Dispatch),16);Check(attach(reinterpret_cast<void*>(&Dispatch))==0,"session metadata hook installs in own lab");
 NativeString rows[3]{};rows[0].Set("synthetic_session@chatroom");rows[1].Set("wxid_synthetic");rows[2].Set("r@chatroom");uint8_t context[80]{};
 *reinterpret_cast<uintptr_t*>(context+56)=reinterpret_cast<uintptr_t>(rows);*reinterpret_cast<uintptr_t*>(context+64)=reinterpret_cast<uintptr_t>(rows)+sizeof(rows);
 using Fn=uint64_t(__fastcall*)(uint64_t,uint64_t,uint64_t,uint64_t);Fn volatile call=&Dispatch;
 Check(call(reinterpret_cast<uint64_t>(context),0,0,0)==0x71839217AA000001ULL,"RCX context and full-width return preserved");Check(state->records==3&&state->groups==2&&state->invalid==0,"group IDs selected from heap and SSO strings, friend excluded");
 Check(state->rows[0].name[0]==0&&state->rows[1].name[0]==0,"no guessed names or message body fields accessed");call(reinterpret_cast<uint64_t>(context),0,0,0);Check(state->groups==2,"repeated ID vector deduplicates metadata");
 (*reinterpret_cast<uintptr_t*>(context+64))++;call(reinterpret_cast<uint64_t>(context),0,0,0);Check(state->invalid==1,"invalid 32-byte vector stride rejected");
 Check(stop(nullptr)==0&&state->restored&&!state->stopTimeout,"session observer stops and restores");Check(memcmp(original,reinterpret_cast<void*>(&Dispatch),16)==0,"original bytes restored");auto before=state->calls;call(0,0,0,0);Check(before==state->calls,"no observations after revoke");
 state->config.consent=1;state->config.epoch=2;
 Check(attach(reinterpret_cast<void*>(&Dispatch))==0,"stopped retained observer rearms without reloading");
 Check(state->groups==0&&state->calls==0&&state->rows[0].room[0]==0,"new round never reuses previous login rows");
 Check(attach(reinterpret_cast<void*>(&Dispatch))==ERROR_BUSY,"active observer cannot be rearmed");
 NativeString next[1]{};next[0].Set("next_session@chatroom");*reinterpret_cast<uintptr_t*>(context+56)=reinterpret_cast<uintptr_t>(next);*reinterpret_cast<uintptr_t*>(context+64)=reinterpret_cast<uintptr_t>(next)+sizeof(next);
 Check(call(reinterpret_cast<uint64_t>(context),0,0,0)==0x71839217AA000001ULL&&state->groups==1&&!strcmp(state->rows[0].room,"next_session@chatroom"),"fresh result contains only the next round group");
 Check(stop(nullptr)==0&&state->restored&&!state->stopTimeout,"second round stops and restores");
 state->config.consent=1;state->config.epoch=3;Check(attach(reinterpret_cast<void*>(&Dispatch))==0,"empty refresh can start after populated round");Check(stop(nullptr)==0&&state->groups==0&&state->rows[0].room[0]==0&&state->restored,"empty refresh is empty rather than stale success");
 // Like production, retain the restored trampoline until this lab process exits.
 printf("PASS %d synthetic recent-session ID checks; no actual client/list claimed.\n",count);return 0;}
