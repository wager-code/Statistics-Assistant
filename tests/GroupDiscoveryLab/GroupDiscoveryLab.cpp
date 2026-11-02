#include "GroupApi.h"
#include <cstdio>
#include <cstring>
#ifdef GROUP_PIPELINE_SOURCE
namespace {
 int checks=0,prepares=0,forbidden=0;bool contact=true;DWORD queryThread=0;
 GroupSqliteApi api{};int (*realStep)(void*)=nullptr;const void* const* extensionTable=nullptr;
 int CaptureExtension(void*,char**,const void* table){extensionTable=static_cast<const void* const*>(table);return 0;}
 void Check(bool value,const char* text){if(!value){printf("FAIL %s\n",text);ExitProcess(1);}checks++;}
 template<class T>T Symbol(HMODULE module,const char* name){auto pointer=GetProcAddress(module,name);Check(pointer!=nullptr,name);return reinterpret_cast<T>(pointer);}
 int Prepare(void* db,const char* sql,int count,void** statement,const char** tail){prepares++;queryThread=GetCurrentThreadId();if(strncmp(sql,"SELECT username,nick_name FROM Contact WHERE username IN (",56)!=0&&strcmp(sql,"SELECT username,nick_name FROM Contact WHERE username GLOB '*@chatroom' ORDER BY username LIMIT 513")!=0)forbidden++;return api.prepare(db,sql,count,statement,tail);}
 const char* Filename(void*,const char*){return contact?"C:/SYNTHETIC/contact.db":"C:/SYNTHETIC/message_0.db";}
 __declspec(noinline) int FakePrepare(void* db,const char* sql,int length,void** stmt,const char** tail){return api.prepare(db,sql,length,stmt,tail);}
 __declspec(noinline) int FakeStep(void* statement){return realStep(statement);}
 int Authorize(void*,int action,const char* table,const char* column,const char*,const char*){if(action==20&&table&&column&&!strcmp(table,"Contact")&&(!strcmp(column,"username")||!strcmp(column,"nick_name")))return 0;if(action==21||(action==31&&column&&!strcmp(column,"glob")))return 0;forbidden++;return 1;}
 void Configure(GroupSnapshot* state,uint32_t epoch){state->config={GroupMagic,2,GetCurrentProcessId(),GetCurrentProcessId(),1,epoch,4,2};strcpy_s(state->rows[0].room,"one@chatroom");strcpy_s(state->rows[1].room,"two@chatroom");}
 struct Worker {void* statement;int result;DWORD thread;};
 DWORD WINAPI Read(void* pointer){auto worker=static_cast<Worker*>(pointer);worker->thread=GetCurrentThreadId();int(*volatile call)(void*)=&FakeStep;worker->result=call(worker->statement);return 0;}
}
int wmain(int argc,wchar_t** argv){
 if(argc!=3)return 2;auto sqlite=LoadLibraryW(argv[2]);auto module=LoadLibraryW(argv[1]);Check(sqlite&&module,"only fixture libraries load");
 auto open=Symbol<int(*)(const char*,void**)>(sqlite,"sqlite3_open");auto close=Symbol<int(*)(void*)>(sqlite,"sqlite3_close");
 auto exec=Symbol<int(*)(void*,const char*,void*,void*,char**)>(sqlite,"sqlite3_exec");auto reset=Symbol<int(*)(void*)>(sqlite,"sqlite3_reset");
 auto authorizer=Symbol<int(*)(void*,int(*)(void*,int,const char*,const char*,const char*,const char*),void*)>(sqlite,"sqlite3_set_authorizer");
 api.prepare=Symbol<decltype(api.prepare)>(sqlite,"sqlite3_prepare_v2");api.bind=Symbol<decltype(api.bind)>(sqlite,"sqlite3_bind_text");realStep=api.step=Symbol<decltype(api.step)>(sqlite,"sqlite3_step");api.finalize=Symbol<decltype(api.finalize)>(sqlite,"sqlite3_finalize");api.columns=Symbol<decltype(api.columns)>(sqlite,"sqlite3_column_count");api.text=Symbol<decltype(api.text)>(sqlite,"sqlite3_column_text");api.bytes=Symbol<decltype(api.bytes)>(sqlite,"sqlite3_column_bytes");api.db=Symbol<decltype(api.db)>(sqlite,"sqlite3_db_handle");api.filename=&Filename;api.readonly=Symbol<decltype(api.readonly)>(sqlite,"sqlite3_stmt_readonly");
 auto autoExtension=Symbol<int(*)(void(*)(void))>(sqlite,"sqlite3_auto_extension");
 auto resetExtensions=Symbol<void(*)()>(sqlite,"sqlite3_reset_auto_extension");
 Check(autoExtension(reinterpret_cast<void(*)(void)>(&CaptureExtension))==0,"register only this process fixture extension callback");
 void* db=nullptr;Check(open(":memory:",&db)==0,"only in-memory synthetic database");
 Check(extensionTable!=nullptr,"real SQLite provides its public extension ABI table");
 const char* symbols[]={"sqlite3_prepare_v2","sqlite3_bind_text","sqlite3_step","sqlite3_finalize","sqlite3_column_count","sqlite3_column_text","sqlite3_column_bytes","sqlite3_db_handle","sqlite3_db_filename","sqlite3_stmt_readonly"};
 for(int i=0;i<10;i++)Check(extensionTable[GroupSqliteSlots[i]]==reinterpret_cast<void*>(GetProcAddress(sqlite,symbols[i])),"production slot resolves the correct real SQLite symbol");
 Check(extensionTable[114]!=extensionTable[116]&&extensionTable[92]!=extensionTable[94],"old miscounted variadic slots rejected by real ABI table");resetExtensions();
 Check(exec(db,"CREATE TABLE Contact(username TEXT PRIMARY KEY,nick_name TEXT,phone TEXT);INSERT INTO Contact VALUES('one@chatroom','合成甲','PRIVATE'),('two@chatroom','合成群😀','PRIVATE'),('outside@chatroom','UNAUTHORIZED','PRIVATE'),('wxid_friend','PRIVATE FRIEND','PRIVATE');",nullptr,nullptr,nullptr)==0,"synthetic contacts with forbidden fields seeded");
 void* statement=nullptr;Check(api.prepare(db,"SELECT 1",-1,&statement,nullptr)==0,"fixture trigger prepared");Check(authorizer(db,&Authorize,nullptr)==0,"independent authorizer blocks extra fields and writes");
 auto state=reinterpret_cast<GroupSnapshot*>(GetProcAddress(module,"GroupState"));using Action=DWORD(WINAPI*)(void*);auto start=Symbol<Action>(module,"GroupStart"),attach=Symbol<Action>(module,"GroupAttachSynthetic"),stop=Symbol<Action>(module,"GroupStop");Check(state&&start(nullptr)==ERROR_ACCESS_DENIED,"live start refused in test executable");
 GroupQueryFixture fixture{GroupQueryFixtureMagic,reinterpret_cast<void*>(&FakeStep),api};fixture.api.prepare=&Prepare;
 Configure(state,1);uint8_t original[21]{};memcpy(original,reinterpret_cast<const uint8_t*>(&FakeStep)-5,21);Check(attach(&fixture)==0,"attach only owned synthetic step");
 Worker worker{statement,0,0};auto thread=CreateThread(nullptr,0,Read,&worker,0,nullptr);Check(thread&&WaitForSingleObject(thread,5000)==WAIT_OBJECT_0,"observed SQLite thread completes");CloseHandle(thread);
 Check(worker.result==100,"original SQLite ROW result preserved");Check(queryThread==worker.thread,"name query stays on the observed SQLite thread");Check(state->status==2&&state->error==0&&state->abi==2,"fixed query completed");
 Check(state->records==2&&state->groups==2,"only known group IDs returned");Check(!strcmp(state->rows[0].name,"合成甲")&&!strcmp(state->rows[1].name,"合成群😀"),"UTF8 names paired by exact ID");Check(state->rows[2].room[0]==0,"unknown groups and friend records absent");Check(prepares==1&&forbidden==0,"only two allowed fields, no writes or arbitrary SQL");
 Check(stop(nullptr)==0&&state->restored&&!state->stopTimeout,"stop restores and drains");Check(!memcmp(original,reinterpret_cast<const uint8_t*>(&FakeStep)-5,21),"entry bytes restored");
 Configure(state,2);contact=false;Check(attach(&fixture)==0,"second isolated grant starts");reset(statement);int(*volatile call)(void*)=&FakeStep;Check(call(statement)==100&&state->status==1&&prepares==1,"message database rejected without querying it");
 contact=true;reset(statement);Check(call(statement)==100&&state->status==2&&prepares==2,"same grant can wait for contact activity");Check(stop(nullptr)==0&&state->restored,"second stop safe");
 Configure(state,3);state->config.consent=0;Check(attach(&fixture)==ERROR_INVALID_PARAMETER,"missing consent rejected");state->config.consent=1;strcpy_s(state->rows[1].room,"one@chatroom");Check(attach(&fixture)==ERROR_INVALID_PARAMETER,"duplicate group IDs rejected");strcpy_s(state->rows[1].room,"wxid_friend");Check(attach(&fixture)==ERROR_INVALID_PARAMETER,"friend identity cannot enter allowlist");
 strcpy_s(state->rows[1].room,"one@chatroom' OR 1=1");Check(attach(&fixture)==ERROR_INVALID_PARAMETER,"SQL-injection-like ID rejected before prepare");Check(prepares==2&&forbidden==0,"rejected grants execute no statements");

 state->config={GroupMagic,3,GetCurrentProcessId(),GetCurrentProcessId(),1,4,5,0};
 Check(attach(&fixture)==0,"explicit group enumeration grant starts");reset(statement);Check(call(statement)==100,"enumeration preserves original result");
 Check(state->status==2&&state->error==0&&state->groups==3&&state->abi==3,"all synthetic groups enumerated without friend");
 Check(!strcmp(state->rows[0].room,"one@chatroom")&&!strcmp(state->rows[1].room,"outside@chatroom")&&!strcmp(state->rows[2].room,"two@chatroom"),"enumeration sorted by actual group ID");
 Check(state->rows[3].room[0]==0&&forbidden==0,"friend and extra columns excluded");Check(stop(nullptr)==0&&state->restored,"enumeration restores entry");
 authorizer(db,nullptr,nullptr);
 Check(exec(db,"DELETE FROM Contact;WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x+1 FROM n WHERE x<513) INSERT INTO Contact SELECT printf('%04d@chatroom',x),'SYNTHETIC','PRIVATE' FROM n",nullptr,nullptr,nullptr)==0,"oversized fixture seeded");authorizer(db,&Authorize,nullptr);
 state->config={GroupMagic,3,GetCurrentProcessId(),GetCurrentProcessId(),1,5,5,0};Check(attach(&fixture)==0,"bounded enumeration starts");reset(statement);call(statement);
 Check(state->status==2&&state->error==0&&state->groups==512&&state->records==513&&state->truncated==1,"513th group flags truncation without overflowing rows");Check(stop(nullptr)==0&&state->restored,"bounded enumeration restores entry");
 authorizer(db,nullptr,nullptr);exec(db,"DELETE FROM Contact",nullptr,nullptr,nullptr);authorizer(db,&Authorize,nullptr);
 state->config={GroupMagic,3,GetCurrentProcessId(),GetCurrentProcessId(),1,6,5,0};Check(attach(&fixture)==0,"empty enumeration starts");reset(statement);call(statement);Check(state->status==2&&state->error==0&&state->groups==0,"empty current account does not replay previous rows");Check(stop(nullptr)==0&&state->restored,"empty enumeration stop safe");
 state->config={GroupMagic,3,GetCurrentProcessId(),GetCurrentProcessId(),1,7,5,1};Check(attach(&fixture)==ERROR_INVALID_PARAMETER,"enumeration rejects ambiguous allowlist config");

 authorizer(db,nullptr,nullptr);exec(db,"INSERT INTO Contact VALUES('prepare@chatroom','PREPARE GROUP','PRIVATE'),('wxid_friend','PRIVATE FRIEND','PRIVATE')",nullptr,nullptr,nullptr);authorizer(db,&Authorize,nullptr);
 fixture.stepTarget=reinterpret_cast<void*>(&FakePrepare);state->config={GroupMagic,3,GetCurrentProcessId(),GetCurrentProcessId(),1,8,6,0};
 Check(attach(&fixture)==0,"prepare-stage enumeration starts");void* prepared=nullptr;
 int(*volatile prep)(void*,const char*,int,void**,const char**)=&FakePrepare;DWORD ownThread=GetCurrentThreadId();
 contact=false;Check(prep(db,"SELECT 1",-1,&prepared,nullptr)==0&&state->status==1,"prepare on other database waits without querying it");api.finalize(prepared);prepared=nullptr;contact=true;
 Check(prep(db,"",-1,&prepared,nullptr)==0&&!prepared,"empty original prepare still supplies a valid connection");
 Check(state->status==2&&state->groups==1,"group enumeration can complete without an original statement");
 Check(prep(db,"SELECT 1",-1,&prepared,nullptr)==0&&prepared,"original prepare returns its own statement");
 Check(state->status==2&&state->error==0&&state->groups==1&&!strcmp(state->rows[0].name,"PREPARE GROUP"),"prepare stage enumerates group without waiting for step");
 Check(queryThread==ownThread&&forbidden==0,"prepare query remains on original thread with field authorizer");
 auto diagnostics=reinterpret_cast<const LONG64*>(GetProcAddress(module,"GroupReadDiagnostics"));Check(diagnostics&&diagnostics[4]==1&&diagnostics[5]==1&&diagnostics[6]==1&&diagnostics[7]==0,"diagnostics distinguish other database from matched contact without strings");
 Check(realStep(prepared)==100,"original caller statement remains valid");api.finalize(prepared);
 Check(stop(nullptr)==0&&state->restored&&!state->stopTimeout,"prepare entry restored and drained");
 api.finalize(statement);authorizer(db,nullptr,nullptr);Check(exec(db,"SELECT phone FROM Contact",nullptr,nullptr,nullptr)==0,"fixture data remains readable and unchanged");Check(close(db)==0,"synthetic database closed");Check(FreeLibrary(module)&&FreeLibrary(sqlite),"fixture modules unload");printf("PASS %d scoped group-name query synthetic checks; no WeChat access or real database.\n",checks);return 0;
}
#else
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
#endif
