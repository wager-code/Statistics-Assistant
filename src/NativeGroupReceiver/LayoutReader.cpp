#include "LayoutReader.h"
#include <cstring>

namespace {
// Factual layout reference: 4.1.10.27 AddMsg notes, not a cross-version ABI.
bool CopyArena(const receiver::Layout& layout, uintptr_t item, size_t offset, uint32_t flag, char* output, size_t capacity) {
    __try {
        if ((*reinterpret_cast<const uint32_t*>(item + 0x6c) & flag) == 0) return false;
        const auto wrapper = *reinterpret_cast<const uintptr_t*>(item + offset);
        if (!wrapper || *reinterpret_cast<const uintptr_t*>(wrapper) != layout.imageBase + layout.stringVtableRva) return false;
        const auto representation = *reinterpret_cast<const uintptr_t*>(wrapper + 8);
        if (!representation) return false;
        const auto length = *reinterpret_cast<const uint64_t*>(representation + 16);
        const auto allocated = *reinterpret_cast<const uint64_t*>(representation + 24);
        if (!length || length >= capacity || allocated < length || allocated > 0x100000) return false;
        const char* source = allocated >= 16 ? *reinterpret_cast<const char* const*>(representation) : reinterpret_cast<const char*>(representation);
        if (!source) return false;
        memcpy(output, source, static_cast<size_t>(length)); output[length] = 0;
        if (memchr(output, 0, static_cast<size_t>(length))) return false;
        return MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, output, static_cast<int>(length), nullptr, 0) > 0;
    } __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}
bool ItemMetadata(const receiver::Layout& layout, uintptr_t item, uint32_t& type, char* room) {
    __try {
        if (*reinterpret_cast<const uintptr_t*>(item) != layout.imageBase + layout.itemVtableRva) return false;
        if ((*reinterpret_cast<const uint32_t*>(item + 0x6c) & 8) == 0) return false;
        type = *reinterpret_cast<const uint32_t*>(item + 0x14);
        return CopyArena(layout, item, 8, 2, room, 256);
    } __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}
void CountRoute(ReceiverSnapshot& state, const char* room) {
    for (auto& route : state.routes) {
        if (route.room[0] == 0 || strcmp(route.room, room) == 0) {
            strcpy_s(route.room, room); route.count++; route.lastTick = GetTickCount64(); return;
        }
    }
    state.routeOverflow = 1;
}
}
namespace receiver {
bool ValidPeer(const char* text) {
    const auto length=strnlen_s(text,256);if(!length||length>=256)return false;
    for(size_t i=0;i<length;i++){const char c=text[i];if(!((c>='0'&&c<='9')||(c>='a'&&c<='z')||(c>='A'&&c<='Z')||c=='_'||c=='-'))return false;}
    return true;
}
bool ValidRoom(const char* text) {
    const auto length = strnlen_s(text, 256);
    constexpr char suffix[] = "@chatroom";
    if (length <= 9 || length >= 256 || strcmp(text + length - 9, suffix) != 0) return false;
    for (size_t i=0; i<length-9; i++) {
        const char c = text[i];
        if (!((c>='0'&&c<='9')||(c>='a'&&c<='z')||(c>='A'&&c<='Z')||c=='_'||c=='-')) return false;
    }
    return true;
}
void ObserveVector(const Layout& layout, const void* vector, ReceiverSnapshot& state, SRWLOCK& writer) {
    if (!TryAcquireSRWLockExclusive(&writer)) { InterlockedIncrement64(reinterpret_cast<volatile LONG64*>(&state.dropped)); return; }
    __try {
        if (state.status != static_cast<uint32_t>(ReceiverStatus::Running) || state.config.magic != ReceiverMagic || state.config.consent != 1) __leave;
        const auto mode = static_cast<ReceiverMode>(state.config.mode);
        if (mode == ReceiverMode::CountOnly) __leave;
        const auto pointers = static_cast<const uintptr_t*>(vector);
        const uintptr_t begin = pointers[0], end = pointers[1];
        if (!begin || end < begin || end-begin > 0x78*1024 || (end-begin)%0x78 != 0) { state.invalid++; __leave; }
        for (uintptr_t item=begin; item<end; item+=0x78) {
            state.items++;
            __try { if (*reinterpret_cast<const uintptr_t*>(item) == layout.imageBase + layout.itemVtableRva) state.vtableMatches++; }
            __except(EXCEPTION_EXECUTE_HANDLER) { state.invalid++; continue; }
            char room[256]{}; uint32_t type = 0;
            if (!ItemMetadata(layout,item,type,room)) { state.invalid++; continue; }
            const bool groupRoom=ValidRoom(room);
            if (!groupRoom&&(mode!=ReceiverMode::SelectedGroups||!ValidPeer(room))) continue;
            if(groupRoom){state.routeReads++; CountRoute(state,room);}
            // No body pointer is read until exact target ID, consent, mode, type and current epoch are checked.
            uint32_t grant=state.config.epoch,sent=0,bits=0;uint64_t messageId=0;
            if(mode==ReceiverMode::SelectedGroups) {
                const ReceiverGroupEntry* chosen=nullptr;
                for(uint32_t n=0;n<ReceiverActiveGroups.count;n++)if(strcmp(room,ReceiverActiveGroups.groups[n].room)==0){chosen=&ReceiverActiveGroups.groups[n];break;}
                if(!chosen){ReceiverLiveStatistics.notSelected++;continue;}
                if(chosen->reserved!=(groupRoom?0u:1u)){state.invalid++;continue;}
                if(!groupRoom){state.routeReads++;CountRoute(state,room);}
                if(type!=1)continue;
                __try {bits=*reinterpret_cast<const uint32_t*>(item+0x6c);if((bits&0x900)==0x900){sent=*reinterpret_cast<const uint32_t*>(item+0x48);messageId=*reinterpret_cast<const uint64_t*>(item+0x50);}}
                __except(EXCEPTION_EXECUTE_HANDLER){state.invalid++;continue;}
                // Verified offline against this exact AddMsg parser: field9 -> +48/bit100;
                // field12 -> +50/bit800. Runtime identity/time still needs controlled live proof.
                if(!sent||!messageId||messageId>0x7fffffffffffffffULL){ReceiverLiveStatistics.missingIdentity++;continue;}
                if(sent<chosen->sinceUnix){ReceiverLiveStatistics.historical++;continue;}
                FILETIME ft{};GetSystemTimeAsFileTime(&ft);ULARGE_INTEGER clock{};clock.LowPart=ft.dwLowDateTime;clock.HighPart=ft.dwHighDateTime;
                uint64_t now=clock.QuadPart/10000000ULL-11644473600ULL;
                if(sent>now+300){ReceiverLiveStatistics.clockRejected++;continue;}grant=chosen->epoch;
            }else if(mode != ReceiverMode::TargetText || type != 1 || !ValidRoom(state.config.targetRoom) || strcmp(room,state.config.targetRoom) != 0) continue;
            state.targetItems++;
            char text[ReceiverTextBytes]{};
            bool identityOnly=mode==ReceiverMode::SelectedGroups&&state.config.heartbeat==1;
            if(!identityOnly){state.bodyReadAttempts++;if (!CopyArena(layout,item,0x20,0x10,text,sizeof(text))) { state.invalid++; continue; }}
            const uint64_t next = state.published + 1;
            auto& slot = state.slots[(next-1)%ReceiverSlots];
            // Sequence zero marks a write in progress. Readers compare the sequence before and after copying.
            InterlockedExchange64(reinterpret_cast<volatile LONG64*>(&slot.sequence),0);
            auto& metadata=ReceiverMessageMeta[(next-1)%ReceiverSlots];InterlockedExchange64(reinterpret_cast<volatile LONG64*>(&metadata.sequence),0);
            metadata.serverId=messageId;metadata.sentUnix=sent;metadata.hasBits=bits;metadata.grantEpoch=grant;
            slot.epoch = grant; slot.observedTick = GetTickCount64();
            strcpy_s(slot.room,room); strcpy_s(slot.raw,text); slot.rawLength = static_cast<uint32_t>(strlen(text));
            MemoryBarrier(); InterlockedExchange64(reinterpret_cast<volatile LONG64*>(&slot.sequence),static_cast<LONG64>(next));
            InterlockedExchange64(reinterpret_cast<volatile LONG64*>(&metadata.sequence),static_cast<LONG64>(next));
            state.published = next;
        }
    } __except (EXCEPTION_EXECUTE_HANDLER) { state.invalid++; }
    ReleaseSRWLockExclusive(&writer);
}
}
