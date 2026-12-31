// Native independent game-facing controller enumeration.
// Use Windows SDK signatures directly: no managed COM vtable, callback or structure marshaling.
#define DIRECTINPUT_VERSION 0x0800
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <objbase.h>
#include <dinput.h>
#include <Xinput.h>
#include <cstddef>
#include <cstdio>
#include <cstring>

namespace {
struct Enumeration {
    unsigned count = 0;
    bool invalid = false;
};

bool print_product(const GUID& g) {
    return std::printf("DINPUT %08lx%04x%04x%02x%02x%02x%02x%02x%02x%02x%02x\n",
        static_cast<unsigned long>(g.Data1), static_cast<unsigned>(g.Data2),
        static_cast<unsigned>(g.Data3), static_cast<unsigned>(g.Data4[0]),
        static_cast<unsigned>(g.Data4[1]), static_cast<unsigned>(g.Data4[2]),
        static_cast<unsigned>(g.Data4[3]), static_cast<unsigned>(g.Data4[4]),
        static_cast<unsigned>(g.Data4[5]), static_cast<unsigned>(g.Data4[6]),
        static_cast<unsigned>(g.Data4[7])) > 0;
}

BOOL CALLBACK enumerate_device(LPCDIDEVICEINSTANCEW instance, LPVOID context) {
    auto* enumeration = static_cast<Enumeration*>(context);
    if (!enumeration) return DIENUM_STOP;
    // Only inspect the fixed GUID prefix; never convert device-name strings.
    constexpr std::size_t required = offsetof(DIDEVICEINSTANCEW, guidProduct) + sizeof(GUID);
    if (!instance || instance->dwSize < required || !print_product(instance->guidProduct)) {
        enumeration->invalid = true;
        return DIENUM_STOP;
    }
    ++enumeration->count;
    return DIENUM_CONTINUE;
}

int self_test() {
    // Exercise the native SDK callback with populated structures: hosted CI usually
    // has no attached physical device and would otherwise skip the callback.
    LPDIENUMDEVICESCALLBACKW callback = &enumerate_device;
    DIDEVICEINSTANCEW elite{};
    elite.dwSize = sizeof(elite);
    elite.guidProduct = {0x0b22045e, 0, 0, {0, 0, 0x50, 0x49, 0x44, 0x56, 0x49, 0x44}};
    DIDEVICEINSTANCEW phone{};
    phone.dwSize = sizeof(phone);
    phone.guidProduct = {0x028e045e, 0, 0, {0, 0, 0x50, 0x49, 0x44, 0x56, 0x49, 0x44}};
    Enumeration test{};
    if (callback(&elite, &test) != DIENUM_CONTINUE || callback(&phone, &test) != DIENUM_CONTINUE ||
        test.invalid || test.count != 2) return 2;
    DIDEVICEINSTANCEW truncated{};
    truncated.dwSize = sizeof(DWORD);
    Enumeration bad{};
    if (callback(&truncated, &bad) != DIENUM_STOP || !bad.invalid || bad.count != 0) return 3;
    std::puts("SELFTEST OK");
    return 0;
}

int probe() {
    unsigned xinput_count = 0;
    for (DWORD index = 0; index < XUSER_MAX_COUNT; ++index) {
        XINPUT_STATE state{};
        const DWORD result = XInputGetState(index, &state);
        if (result == ERROR_SUCCESS) ++xinput_count;
        else if (result != ERROR_DEVICE_NOT_CONNECTED) {
            std::fprintf(stderr, "XInputGetState failed: %lu\n", static_cast<unsigned long>(result));
            return 1;
        }
    }
    std::printf("XINPUT %u\n", xinput_count);
    std::fflush(stdout);

    const HRESULT init = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    if (FAILED(init)) {
        std::fprintf(stderr, "COM initialization failed: 0x%08lx\n", static_cast<unsigned long>(init));
        return 1;
    }
    IDirectInput8W* input = nullptr;
    HRESULT result = DirectInput8Create(GetModuleHandleW(nullptr), DIRECTINPUT_VERSION,
        IID_IDirectInput8W, reinterpret_cast<void**>(&input), nullptr);
    if (FAILED(result) || !input) {
        std::fprintf(stderr, "DirectInput8Create failed: 0x%08lx\n", static_cast<unsigned long>(result));
        CoUninitialize();
        return 1;
    }
    Enumeration enumeration{};
    result = input->EnumDevices(DI8DEVCLASS_GAMECTRL, &enumerate_device, &enumeration, DIEDFL_ATTACHEDONLY);
    input->Release();
    CoUninitialize();
    if (FAILED(result) || enumeration.invalid) {
        std::fprintf(stderr, "DirectInput enumeration incomplete: 0x%08lx\n", static_cast<unsigned long>(result));
        return 1;
    }
    std::puts("OK");
    return 0;
}
}

int main(int argc, char** argv) {
    if (argc == 2 && std::strcmp(argv[1], "--self-test") == 0) return self_test();
    if (argc != 1) return 1;
    return probe();
}
