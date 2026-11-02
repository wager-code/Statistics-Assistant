#pragma once
#include <stdint.h>
namespace profile {
    constexpr wchar_t Version[] = L"4.1.10.27";
    constexpr uintptr_t ReceiveRva = 0x16d5180;
    constexpr uintptr_t ItemVtableRva = 0x83df408;
    constexpr uintptr_t StringVtableRva = 0x82643a8;
    // Only a real exact-version metadata/ABI/recovery experiment may change this gate.
    // Synthetic host tests cannot turn local WeChat compatibility on.
    constexpr bool RealClientAbiVerified = false;
    constexpr bool PrivateClientAbiVerified = false;
    // Actual 2026-10-27 23:01-23:02 controlled routing experiment: 3 items, same room,
    // matching vtables, no body reads, entry restored. This is NOT body/identity verification.
    constexpr bool ControlledRoutingObserved = true;
    constexpr char PreviewRoom[] = "10000000000@chatroom";
    constexpr uint32_t PreviewConsent = 0x50525631;
    constexpr uint32_t GroupMonitorConsent=0x4752504d;
}
