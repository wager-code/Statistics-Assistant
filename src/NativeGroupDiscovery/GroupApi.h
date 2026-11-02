#pragma once
#include <windows.h>
#include <stdint.h>
constexpr uint32_t GroupMagic=0x47525031;
constexpr size_t GroupLimit=512;
struct GroupConfig {uint32_t magic,abi,hostPid,targetPid,consent,epoch,reserved0,reserved1;};
struct GroupRow {char room[256],name[512];uint64_t revision;};
struct GroupSnapshot {
 uint32_t magic,abi,status,error;
 uint64_t calls,records,groups,invalid,dropped,active;
 uint32_t restored,stopTimeout,truncated,synthetic;
 GroupConfig config;GroupRow rows[GroupLimit];
};
static_assert(sizeof(GroupConfig)==32&&sizeof(GroupRow)==776&&sizeof(GroupSnapshot)==397424);
#ifdef GROUP_PIPELINE_SOURCE
// sqlite3ext.h keeps the variadic mprintf/xsnprintf/log slots in its ABI.
// Validate these against a real SQLite extension table in the native lab.
constexpr int GroupSqliteSlots[]={116,10,94,57,22,36,20,49,180,185};
constexpr uintptr_t GroupSqliteRvas[]={0x506e970,0x5043340,0x5041b60,0x50412d0,0x5042250,0x5042670,0x5042360,0x2456910,0x32ca9e0,0x5043720};
// Public SQLite C ABI, restricted to the functions needed for the fixed query.
struct GroupSqliteApi {
 int (*prepare)(void*,const char*,int,void**,const char**);
 int (*bind)(void*,int,const char*,int,void(*)(void*));
 int (*step)(void*);
 int (*finalize)(void*);
 int (*columns)(void*);
 const unsigned char* (*text)(void*,int);
 int (*bytes)(void*,int);
 void* (*db)(void*);
 const char* (*filename)(void*,const char*);
 int (*readonly)(void*);
};
struct GroupQueryFixture {uint64_t magic;void* stepTarget;GroupSqliteApi api;};
constexpr uint64_t GroupQueryFixtureMagic=0x4752514c414231ULL;
#endif
extern "C" {__declspec(dllexport) extern GroupSnapshot GroupState;__declspec(dllexport) DWORD WINAPI GroupStart(void*);__declspec(dllexport) DWORD WINAPI GroupStop(void*);}
