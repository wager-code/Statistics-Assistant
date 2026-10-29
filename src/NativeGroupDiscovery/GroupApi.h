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
extern "C" {__declspec(dllexport) extern GroupSnapshot GroupState;__declspec(dllexport) DWORD WINAPI GroupStart(void*);__declspec(dllexport) DWORD WINAPI GroupStop(void*);}
