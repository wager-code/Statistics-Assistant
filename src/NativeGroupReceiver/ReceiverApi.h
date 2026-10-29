#pragma once
#include <windows.h>
#include <stdint.h>

constexpr uint32_t ReceiverMagic = 0x57585231;
constexpr size_t ReceiverSlots = 32;
constexpr size_t ReceiverTextBytes = 4096;
constexpr size_t ReceiverRouteSlots = 32;
enum class ReceiverMode : uint32_t { CountOnly = 1, RouteMetadata = 2, TargetText = 3, SelectedGroups=4 };
enum class ReceiverStatus : uint32_t { Idle = 0, Running = 1, Paused = 2, Stopped = 3, Failed = 4 };
struct ReceiverConfig {
    uint32_t magic, abi, hostPid, targetPid;
    uint32_t mode, consent, epoch, reserved;
    uint8_t session[16];
    char targetRoom[256];
    uint64_t heartbeat;
};
struct ReceiverRoute { uint64_t count, lastTick; char room[256]; };
struct ReceiverSlot {
    uint64_t sequence, observedTick;
    uint32_t epoch, rawLength;
    char room[256];
    char raw[ReceiverTextBytes];
};
struct ReceiverSnapshot {
    uint32_t magic, abi, status, error;
    uint64_t calls, items, vtableMatches, routeReads, targetItems, bodyReadAttempts;
    uint64_t published, dropped, invalid, active;
    uint32_t originalRestored, stopTimedOut, routeOverflow, reserved;
    ReceiverConfig config;
    ReceiverRoute routes[ReceiverRouteSlots];
    ReceiverSlot slots[ReceiverSlots];
};
static_assert(sizeof(ReceiverConfig) == 312);
static_assert(sizeof(ReceiverSlot) == 4376);
static_assert(sizeof(ReceiverSnapshot) == 149160);
struct ReceiverGroupEntry {char room[256];uint32_t epoch,reserved;uint64_t sinceUnix;};
struct ReceiverGroupSelection {uint32_t magic,abi,count,revision;uint8_t session[16];ReceiverGroupEntry groups[64];};
struct ReceiverMessageMetadata {uint64_t sequence,serverId;uint32_t sentUnix,hasBits,grantEpoch,reserved;};
struct ReceiverLiveStats {uint64_t historical,missingIdentity,notSelected,clockRejected;};
static_assert(sizeof(ReceiverGroupEntry)==272&&sizeof(ReceiverGroupSelection)==17440&&sizeof(ReceiverMessageMetadata)==32);
extern ReceiverGroupSelection ReceiverActiveGroups;
extern "C" {
    __declspec(dllexport) extern ReceiverGroupSelection ReceiverGroupRequest;
    __declspec(dllexport) extern ReceiverMessageMetadata ReceiverMessageMeta[ReceiverSlots];
    __declspec(dllexport) extern ReceiverLiveStats ReceiverLiveStatistics;
    __declspec(dllexport) extern ReceiverSnapshot ReceiverState;
    __declspec(dllexport) DWORD WINAPI ReceiverStart(void* unused);
    __declspec(dllexport) DWORD WINAPI ReceiverStartCounts(void* unused);
    __declspec(dllexport) DWORD WINAPI ReceiverStartRouting(void* unused);
    __declspec(dllexport) DWORD WINAPI ReceiverStartTargetPreview(void* unused);
    __declspec(dllexport) DWORD WINAPI ReceiverStartSelectedGroups(void* unused);
    __declspec(dllexport) DWORD WINAPI ReceiverApplyGroups(void* unused);
    __declspec(dllexport) DWORD WINAPI ReceiverPause(void* unused);
    __declspec(dllexport) DWORD WINAPI ReceiverResume(void* unused);
    __declspec(dllexport) DWORD WINAPI ReceiverStop(void* unused);
}
