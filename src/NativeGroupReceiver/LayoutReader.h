#pragma once
#include "ReceiverApi.h"
namespace receiver {
    struct Layout { uintptr_t imageBase; uintptr_t itemVtableRva; uintptr_t stringVtableRva; };
    bool ValidRoom(const char* text);
    bool ValidPeer(const char* text);
    void ObserveVector(const Layout& layout, const void* vector, ReceiverSnapshot& state, SRWLOCK& writer);
}
