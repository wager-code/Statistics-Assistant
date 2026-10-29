#include "GroupApi.h"
#include <cstdio>
#include <cstring>
namespace {
 int checks=0;void Check(bool ok,const char* message){if(!ok){printf("FAIL %s\n",message);ExitProcess(1);}checks++;}
 __declspec(noinline) uint64_t __fastcall Dispatch(uint64_t,uint64_t,const uintptr_t*,uint64_t){return 0x12345678ABCDEFFFULL;}
 struct String {union{char inlineBytes[16];const char* heap;};uint64_t length,capacity;};
 struct Record {uint8_t bytes[1080]{};void Set(size_t offset,const char* text){auto str=reinterpret_cast<String*>(bytes+offset);str->heap=text;str->length=strlen(text);str->capacity=1024;}};
}
int wmain(int argc,wchar_t** argv){if(argc!=2)return 2;auto dll=LoadLibraryW(argv[1]);Check(dll!=nullptr,"own DLL loads");
 auto state=reinterpret_cast<GroupSnapshot*>(GetProcAddress(dll,"GroupState"));using Action=DWORD(WINAPI*)(void*);
 auto attach=reinterpret_cast<Action>(GetProcAddress(dll,"GroupAttachSynthetic"));auto stop=reinterpret_cast<Action>(GetProcAddress(dll,"GroupStop"));auto real=reinterpret_cast<Action>(GetProcAddress(dll,"GroupStart"));
 Check(state&&attach&&stop&&real,"exports and ABI");Check(real(nullptr)==ERROR_ACCESS_DENIED,"real entry never runs in lab");
 state->config={GroupMagic,1,GetCurrentProcessId(),GetCurrentProcessId(),1,1,0,0};uint8_t original[16]{};memcpy(original,reinterpret_cast<void*>(&Dispatch),16);
 Check(attach(reinterpret_cast<void*>(&Dispatch))==0,"MinHook installation");using Fn=uint64_t(__fastcall*)(uint64_t,uint64_t,const uintptr_t*,uint64_t);Fn volatile call=&Dispatch;
 Record group,friendRecord;group.Set(8,"synthetic@chatroom");group.Set(216,"合成群名称");uintptr_t vector[2]={reinterpret_cast<uintptr_t>(&group),reinterpret_cast<uintptr_t>(&group)+1080};
 Check(call(0,reinterpret_cast<uint64_t>(vector),vector,0)==0x12345678ABCDEFFFULL,"full-width return and R8 vector preserved");Check(state->groups==1&&strcmp(state->rows[0].name,"合成群名称")==0,"group-only ID/name copied");
 call(0,reinterpret_cast<uint64_t>(vector),vector,0);Check(state->groups==1&&state->rows[0].revision==2,"duplicate ID stable");group.Set(216,"改名后的合成群");call(0,reinterpret_cast<uint64_t>(vector),vector,0);Check(state->groups==1&&state->rows[0].revision==4,"rename replaces metadata without creating another group");
 friendRecord.Set(8,"wxid_synthetic_friend");*reinterpret_cast<uintptr_t*>(friendRecord.bytes+216)=1;*reinterpret_cast<uint64_t*>(friendRecord.bytes+232)=400;*reinterpret_cast<uint64_t*>(friendRecord.bytes+240)=1024;
 vector[0]=reinterpret_cast<uintptr_t>(&friendRecord);vector[1]=vector[0]+1080;call(0,reinterpret_cast<uint64_t>(vector),vector,0);Check(state->groups==1&&state->invalid==0,"friend nickname bad pointer never touched");
 vector[1]++;call(0,reinterpret_cast<uint64_t>(vector),vector,0);Check(state->invalid==1,"invalid stride rejected");
 Check(stop(nullptr)==0&&state->restored==1&&!state->stopTimeout,"stop restores and drains");Check(memcmp(original,reinterpret_cast<void*>(&Dispatch),16)==0,"entry bytes unchanged after stop");
 uint64_t before=state->calls;call(0,reinterpret_cast<uint64_t>(vector),vector,0);Check(state->calls==before&&state->config.consent==0,"revoked hook no longer observes");Check(FreeLibrary(dll)!=0,"synthetic DLL unload");printf("PASS %d group-metadata synthetic checks; no WeChat access or complete-list claim.\n",checks);return 0;}
