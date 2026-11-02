#include "GroupApi.h"
#include "MinHook.h"
#include <cstring>
#include <cwchar>

// Independent, fixed-field reader. No key/open/exec/write APIs, arbitrary SQL,
// statement tracing, friend records, or message tables are exposed.
extern "C" __declspec(dllexport) GroupSnapshot GroupState{};
extern "C" __declspec(dllexport) uint32_t GroupSqliteContractRevision=2;
// Counts only. No filenames, SQL, bindings, rows or user identifiers.
struct ReadDiagnostics {volatile LONG64 reentrant,nonReadonly,noConnection,noFilename,otherDatabase,contactDatabase,claims,exceptions,prepareFailed,prepareEmpty;};
extern "C" __declspec(dllexport) ReadDiagnostics GroupReadDiagnostics{};
static_assert(sizeof(ReadDiagnostics)==80);
extern "C" __declspec(dllexport) uint32_t GroupReadDiagnosticsBytes=sizeof(ReadDiagnostics);
void Count(volatile LONG64& value){InterlockedIncrement64(&value);}
namespace {
 SRWLOCK lifecycle=SRWLOCK_INIT;
 GroupSqliteApi api{};
 int (*originalStep)(void*)=nullptr;
 int (*originalPrepare)(void*,const char*,int,void**,const char**)=nullptr;bool prepareSource=false;
 void* target=nullptr;
 bool installed=false;
 LONG claimed=0;
 uint8_t originalBytes[21]{};
 char allowed[GroupLimit][256]{};
 uint32_t allowedCount=0;
 bool enumerateGroups=false;
 thread_local bool reading=false;
 struct WatchOwner {HANDLE process;uint32_t pid,epoch;};

 bool IsLab(){wchar_t path[32768]{};GetModuleFileNameW(nullptr,path,32768);auto name=wcsrchr(path,L'\\');return _wcsicmp(name?name+1:path,L"GroupDiscoveryLab.exe")==0;}
 bool Room(const char* id){size_t n=strnlen_s(id,256);if(n<=9||n>=256||strcmp(id+n-9,"@chatroom"))return false;for(size_t i=0;i<n-9;i++){char c=id[i];if(!((c>='0'&&c<='9')||(c>='a'&&c<='z')||(c>='A'&&c<='Z')||c=='_'||c=='-'))return false;}return true;}
 bool ContactFile(const char* path){if(!path||strnlen_s(path,32768)>=32768)return false;auto slash=strrchr(path,'\\');auto forward=strrchr(path,'/');if(forward&&(!slash||forward>slash))slash=forward;return _stricmp(slash?slash+1:path,"contact.db")==0;}
 int Index(const unsigned char* id,int length){if(!id||length<=9||length>=256||memchr(id,0,length))return -1;for(uint32_t i=0;i<allowedCount;i++)if(strlen(allowed[i])==static_cast<size_t>(length)&&!memcmp(allowed[i],id,length))return static_cast<int>(i);return -1;}
 bool ApiPresent(){return api.prepare&&api.bind&&api.step&&api.finalize&&api.columns&&api.text&&api.bytes&&api.db&&api.filename&&api.readonly;}

 bool LoadProfile(){
  auto image=reinterpret_cast<uint8_t*>(GetModuleHandleW(L"Weixin.dll"));if(!image)return false;
  // Slot order is the stable public sqlite3ext.h ABI. RVAs were read from the
  // hash-matched signed 4.1.10.27 image, not inferred from a different version.
  const auto& slots=GroupSqliteSlots;const auto& rvas=GroupSqliteRvas;
  void* functions[10]{};
  __try{auto table=reinterpret_cast<void**>(image+0x8bb0d38);for(size_t i=0;i<10;i++){if(table[slots[i]]!=image+rvas[i])return false;functions[i]=table[slots[i]];}}
  __except(EXCEPTION_EXECUTE_HANDLER){return false;}
  static_assert(sizeof(api)==sizeof(functions));memcpy(&api,functions,sizeof(api));return true;
 }

 int Query(void* db){
  char sql[2048]="SELECT username,nick_name FROM Contact WHERE username IN (";
  if(enumerateGroups)strcpy_s(sql,"SELECT username,nick_name FROM Contact WHERE username GLOB '*@chatroom' ORDER BY username LIMIT 513");
  else {for(uint32_t i=0;i<allowedCount;i++)strcat_s(sql,i?",?":"?");strcat_s(sql,") LIMIT 512");}
  void* statement=nullptr;int rc=api.prepare(db,sql,-1,&statement,nullptr);
  if(rc!=0||!statement){if(statement)api.finalize(statement);return rc?rc:21;}
  if(api.readonly(statement)!=1||api.columns(statement)!=2){api.finalize(statement);return 21;}
  for(uint32_t i=0;i<allowedCount;i++){rc=api.bind(statement,static_cast<int>(i+1),allowed[i],static_cast<int>(strlen(allowed[i])),nullptr);if(rc!=0){api.finalize(statement);return rc;}}
  while(GroupState.config.consent==1&&(rc=(prepareSource?api.step(statement):originalStep(statement)))==100){
   GroupState.records++;
   int idBytes=api.bytes(statement,0);const auto id=api.text(statement,0);int index=-1;
   if(enumerateGroups){
    char room[256]{};if(!id||idBytes<=9||idBytes>=256||memchr(id,0,idBytes)){GroupState.invalid++;continue;}
    memcpy(room,id,idBytes);if(!Room(room)){GroupState.invalid++;continue;}
    if(GroupState.groups>=GroupLimit){GroupState.truncated=1;rc=101;break;}
    index=static_cast<int>(GroupState.groups++);auto& row=GroupState.rows[index];
    row.revision=1;strcpy_s(row.room,room);MemoryBarrier();row.revision=2;
   }else index=Index(id,idBytes);
   if(index<0){GroupState.invalid++;continue;} // Do not read a non-allowed name.
   int bytes=api.bytes(statement,1);const auto text=api.text(statement,1);
   if(!text||bytes<=0)continue;
   if(bytes>=512||memchr(text,0,bytes)||MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,reinterpret_cast<const char*>(text),bytes,nullptr,0)<=0){GroupState.invalid++;continue;}
   auto& row=GroupState.rows[index];InterlockedIncrement64(reinterpret_cast<volatile LONG64*>(&row.revision));memcpy(row.name,text,bytes);row.name[bytes]=0;MemoryBarrier();InterlockedIncrement64(reinterpret_cast<volatile LONG64*>(&row.revision));
  }
  int final=api.finalize(statement);
  if(GroupState.config.consent!=1)return 9;
  return rc==101?final:rc;
 }
 void TryReadConnection(void* db){
  __try{
   if(reading){Count(GroupReadDiagnostics.reentrant);return;}
   if(GroupState.status!=1||GroupState.config.consent!=1)return;
   if(!db){Count(GroupReadDiagnostics.noConnection);return;}
   const char* path=api.filename(db,"main");if(!path||!path[0]){Count(GroupReadDiagnostics.noFilename);return;}
   if(!ContactFile(path)){Count(GroupReadDiagnostics.otherDatabase);return;}
   Count(GroupReadDiagnostics.contactDatabase);
   if(InterlockedCompareExchange(&claimed,1,0)!=0)return;
   Count(GroupReadDiagnostics.claims);reading=true;GroupState.error=static_cast<uint32_t>(Query(db));reading=false;
   MemoryBarrier();if(GroupState.config.consent==1)InterlockedExchange(reinterpret_cast<volatile LONG*>(&GroupState.status),2);
  }__except(EXCEPTION_EXECUTE_HANDLER){Count(GroupReadDiagnostics.exceptions);reading=false;GroupState.error=ERROR_INVALID_DATA;InterlockedExchange(reinterpret_cast<volatile LONG*>(&GroupState.status),2);}
 }
 void TryRead(void* statement){
  __try{if(api.readonly(statement)!=1){Count(GroupReadDiagnostics.nonReadonly);return;}TryReadConnection(api.db(statement));}
  __except(EXCEPTION_EXECUTE_HANDLER){Count(GroupReadDiagnostics.exceptions);}
 }
 int HookStep(void* statement){
  InterlockedIncrement64(reinterpret_cast<volatile LONG64*>(&GroupState.active));InterlockedIncrement64(reinterpret_cast<volatile LONG64*>(&GroupState.calls));
  const int result=originalStep(statement);TryRead(statement);
  InterlockedDecrement64(reinterpret_cast<volatile LONG64*>(&GroupState.active));return result;
 }
 int HookPrepare(void* db,const char* sql,int length,void** statement,const char** tail){
  InterlockedIncrement64(reinterpret_cast<volatile LONG64*>(&GroupState.active));
  InterlockedIncrement64(reinterpret_cast<volatile LONG64*>(&GroupState.calls));
  // Forward the existing query unchanged; never inspect or retain its SQL or bindings.
  int result=originalPrepare(db,sql,length,statement,tail);
  if(result==0){if(!statement||!*statement)Count(GroupReadDiagnostics.prepareEmpty);TryReadConnection(db);}
  else Count(GroupReadDiagnostics.prepareFailed);
  InterlockedDecrement64(reinterpret_cast<volatile LONG64*>(&GroupState.active));return result;
 }
 DWORD Attach(void* address,bool synthetic){
  const bool enumeration=GroupState.config.abi==3&&(GroupState.config.reserved0==5||GroupState.config.reserved0==6);
  const bool scoped=GroupState.config.abi==2&&GroupState.config.reserved0==4;
  if(!ApiPresent()||!address||GroupState.config.magic!=GroupMagic||(!enumeration&&!scoped)||GroupState.config.consent!=1||GroupState.config.targetPid!=GetCurrentProcessId()||GroupState.config.epoch==0||GroupState.active)return ERROR_INVALID_PARAMETER;
  uint32_t count=GroupState.config.reserved1;if(enumeration?count!=0:(count==0||count>GroupLimit))return ERROR_INVALID_PARAMETER;
  for(uint32_t i=0;i<count;i++){if(!Room(GroupState.rows[i].room))return ERROR_INVALID_PARAMETER;for(uint32_t j=0;j<i;j++)if(!strcmp(GroupState.rows[j].room,GroupState.rows[i].room))return ERROR_INVALID_PARAMETER;}
  for(uint32_t i=0;i<count;i++)strcpy_s(allowed[i],GroupState.rows[i].room);allowedCount=count;enumerateGroups=enumeration;prepareSource=GroupState.config.reserved0==6;
  if(installed){if(target!=address||!GroupState.restored||GroupState.stopTimeout)return ERROR_BUSY;}
  else{
   auto init=MH_Initialize();if(init!=MH_OK&&init!=MH_ERROR_ALREADY_INITIALIZED)return ERROR_INVALID_FUNCTION;
   memcpy(originalBytes,static_cast<const uint8_t*>(address)-5,21);
   if(MH_CreateHook(address,prepareSource?reinterpret_cast<void*>(&HookPrepare):reinterpret_cast<void*>(&HookStep),prepareSource?reinterpret_cast<void**>(&originalPrepare):reinterpret_cast<void**>(&originalStep))!=MH_OK)return ERROR_INVALID_FUNCTION;
   target=address;installed=true;
  }
  memset(&GroupReadDiagnostics,0,sizeof(GroupReadDiagnostics));memset(GroupState.rows,0,sizeof(GroupState.rows));for(uint32_t i=0;i<count;i++)strcpy_s(GroupState.rows[i].room,allowed[i]);
  GroupState.magic=GroupMagic;GroupState.abi=enumeration?3:2;GroupState.error=0;GroupState.calls=GroupState.records=GroupState.invalid=GroupState.dropped=GroupState.active=0;GroupState.groups=count;GroupState.restored=GroupState.stopTimeout=GroupState.truncated=0;GroupState.synthetic=synthetic?1:0;claimed=0;GroupState.status=1;
  if(MH_EnableHook(target)!=MH_OK){GroupState.config.consent=0;GroupState.status=3;return ERROR_INVALID_FUNCTION;}return 0;
 }
 DWORD StopLocked(){
  GroupState.config.consent=0;GroupState.status=3;DWORD result=0;
  if(installed){auto disabled=MH_DisableHook(target);if(disabled!=MH_OK&&disabled!=MH_ERROR_DISABLED)result=ERROR_INVALID_FUNCTION;
   auto until=GetTickCount64()+2000;while(GroupState.active&&GetTickCount64()<until)Sleep(1);
   GroupState.stopTimeout=GroupState.active?1:0;GroupState.restored=memcmp(static_cast<const uint8_t*>(target)-5,originalBytes,21)==0;
   if(GroupState.synthetic&&GroupState.restored&&!GroupState.stopTimeout){MH_RemoveHook(target);installed=false;originalStep=nullptr;originalPrepare=nullptr;}
  }return result;
 }
 DWORD WINAPI Watch(void* context){auto owner=static_cast<WatchOwner*>(context);WaitForSingleObject(owner->process,120000);CloseHandle(owner->process);AcquireSRWLockExclusive(&lifecycle);if(GroupState.config.hostPid==owner->pid&&GroupState.config.epoch==owner->epoch)StopLocked();ReleaseSRWLockExclusive(&lifecycle);HeapFree(GetProcessHeap(),0,owner);return 0;}
}
extern "C" DWORD WINAPI GroupStart(void*){
 if(IsLab())return ERROR_ACCESS_DENIED;
 wchar_t exe[32768]{};GetModuleFileNameW(nullptr,exe,32768);auto name=wcsrchr(exe,L'\\');if(_wcsicmp(name?name+1:exe,L"Weixin.exe"))return ERROR_ACCESS_DENIED;
 if(!LoadProfile())return ERROR_REVISION_MISMATCH;
 HANDLE host=OpenProcess(SYNCHRONIZE,FALSE,GroupState.config.hostPid);if(!host)return ERROR_INVALID_PARAMETER;
 auto owner=static_cast<WatchOwner*>(HeapAlloc(GetProcessHeap(),HEAP_ZERO_MEMORY,sizeof(WatchOwner)));if(!owner){CloseHandle(host);return ERROR_OUTOFMEMORY;}
 owner->process=host;owner->pid=GroupState.config.hostPid;owner->epoch=GroupState.config.epoch;
 AcquireSRWLockExclusive(&lifecycle);DWORD result=Attach(GroupState.config.reserved0==6?reinterpret_cast<void*>(api.prepare):reinterpret_cast<void*>(api.step),false);
 if(!result){HMODULE self{};GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_PIN,reinterpret_cast<LPCWSTR>(&GroupStart),&self);HANDLE watcher=CreateThread(nullptr,0,Watch,owner,0,nullptr);if(watcher)CloseHandle(watcher);else{StopLocked();result=ERROR_OUTOFMEMORY;}}
 ReleaseSRWLockExclusive(&lifecycle);if(result){CloseHandle(host);HeapFree(GetProcessHeap(),0,owner);}return result;
}
extern "C" __declspec(dllexport) DWORD WINAPI GroupAttachSynthetic(void* pointer){
 if(!IsLab()||!pointer)return ERROR_ACCESS_DENIED;auto fixture=static_cast<GroupQueryFixture*>(pointer);if(fixture->magic!=GroupQueryFixtureMagic)return ERROR_INVALID_PARAMETER;
 HMODULE owner{};if(!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,reinterpret_cast<LPCWSTR>(fixture->stepTarget),&owner)||owner!=GetModuleHandleW(nullptr))return ERROR_ACCESS_DENIED;
 api=fixture->api;AcquireSRWLockExclusive(&lifecycle);auto result=Attach(fixture->stepTarget,true);ReleaseSRWLockExclusive(&lifecycle);return result;
}
extern "C" DWORD WINAPI GroupStop(void*){AcquireSRWLockExclusive(&lifecycle);auto result=StopLocked();ReleaseSRWLockExclusive(&lifecycle);return result;}
BOOL WINAPI DllMain(HINSTANCE,DWORD,LPVOID){return TRUE;}
