// SekoVhidClient.cpp - minimal user-mode client of the SekoVhid driver.
//
// Finds the device through its interface GUID, opens it, and sends: a small relative mouse move, a
// left click, and a tap of the "A" key. Must run elevated: the device only admits SYSTEM and
// Administrators (see SekoVhid.inf).
//
// Build (x64 Native Tools Command Prompt):
//     cl /nologo /W4 /WX /EHsc /std:c++17 /I ..\inc SekoVhidClient.cpp cfgmgr32.lib
// or build SekoVhidClient.vcxproj from driver/SekoVhid.sln.

#include <windows.h>
#include <cfgmgr32.h>
#include <initguid.h>   // emits GUID_DEVINTERFACE_SEKOVHID's storage in this file
#include "SekoVhidIoctl.h"

#include <cstdio>
#include <string>
#include <vector>

namespace {

// Owns a HANDLE and closes it exactly once (no leaked handle on any return path).
class UniqueHandle {
public:
    explicit UniqueHandle(HANDLE h = INVALID_HANDLE_VALUE) noexcept : h_(h) {}
    ~UniqueHandle() { if (valid()) CloseHandle(h_); }
    UniqueHandle(const UniqueHandle&) = delete;
    UniqueHandle& operator=(const UniqueHandle&) = delete;
    bool valid() const noexcept { return h_ != INVALID_HANDLE_VALUE && h_ != nullptr; }
    HANDLE get() const noexcept { return h_; }
private:
    HANDLE h_;
};

// Returns the device path of the first present SekoVhid interface, or an empty string.
std::wstring FindDevicePath()
{
    // The list can change between the size query and the read (device arriving/leaving): retry.
    for (int attempt = 0; attempt < 3; ++attempt) {
        ULONG chars = 0;
        CONFIGRET cr = CM_Get_Device_Interface_List_SizeW(
            &chars, const_cast<GUID*>(&GUID_DEVINTERFACE_SEKOVHID), nullptr,
            CM_GET_DEVICE_INTERFACE_LIST_PRESENT);
        if (cr != CR_SUCCESS || chars <= 1) {
            return {};
        }

        std::vector<wchar_t> list(chars);
        cr = CM_Get_Device_Interface_ListW(
            const_cast<GUID*>(&GUID_DEVINTERFACE_SEKOVHID), nullptr, list.data(), chars,
            CM_GET_DEVICE_INTERFACE_LIST_PRESENT);
        if (cr == CR_BUFFER_SMALL) {
            continue;
        }
        if (cr != CR_SUCCESS) {
            return {};
        }
        return std::wstring(list.data()); // multi-sz: the first entry ends at the first NUL
    }
    return {};
}

bool SendRaw(HANDLE device, DWORD code, const void* input, DWORD inputSize, const char* what)
{
    DWORD returned = 0;
    BOOL ok = DeviceIoControl(device, code, const_cast<void*>(input), inputSize,
                              nullptr, 0, &returned, nullptr);
    if (!ok) {
        std::fprintf(stderr, "%s failed: error %lu\n", what, GetLastError());
        return false;
    }
    std::printf("%s: OK\n", what);
    return true;
}

template <typename T>
bool Send(HANDLE device, DWORD code, const T& input, const char* what)
{
    return SendRaw(device, code, &input, static_cast<DWORD>(sizeof(T)), what);
}

} // namespace

int wmain()
{
    const std::wstring path = FindDevicePath();
    if (path.empty()) {
        std::fprintf(stderr, "SekoVhid device not found. Is the driver installed and started?\n");
        return 1;
    }

    // GENERIC_WRITE matches the FILE_WRITE_ACCESS the IOCTLs require. The device is exclusive:
    // a second client gets ERROR_ACCESS_DENIED / ERROR_SHARING_VIOLATION until this one closes.
    UniqueHandle device(CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, OPEN_EXISTING,
                                    FILE_ATTRIBUTE_NORMAL, nullptr));
    if (!device.valid()) {
        DWORD error = GetLastError();
        std::fprintf(stderr, "Cannot open the device: error %lu%s\n", error,
                     error == ERROR_ACCESS_DENIED ? " (run as Administrator; or another client holds it)" : "");
        return 1;
    }

    bool ok = true;

    // 1) Move the pointer 50 mickeys right and 20 up (relative, subject to pointer acceleration).
    SEKOVHID_MOUSE_MOVE move = { 50, -20 };
    ok = Send(device.get(), IOCTL_SEKOVHID_MOUSE_MOVE, move, "Mouse move") && ok;

    // 2) Left click with a 30 ms hold: DOWN, wait in user mode, UP. (SEKOVHID_ACTION_CLICK would
    //    send both reports back to back, which some applications do not register.)
    SEKOVHID_MOUSE_BUTTON down = { SEKOVHID_BUTTON_LEFT, SEKOVHID_ACTION_DOWN };
    SEKOVHID_MOUSE_BUTTON up   = { SEKOVHID_BUTTON_LEFT, SEKOVHID_ACTION_UP };
    ok = Send(device.get(), IOCTL_SEKOVHID_MOUSE_BUTTON, down, "Left button down") && ok;
    Sleep(30);
    ok = Send(device.get(), IOCTL_SEKOVHID_MOUSE_BUTTON, up, "Left button up") && ok;

    // 3) Tap the "A" key (HID usage 0x04) in one call.
    SEKOVHID_KEY keyA = { 0x04, SEKOVHID_ACTION_CLICK };
    ok = Send(device.get(), IOCTL_SEKOVHID_KEY, keyA, "Key A tap") && ok;

    // Not strictly needed (closing the handle releases everything too), shown for completeness.
    ok = SendRaw(device.get(), IOCTL_SEKOVHID_RELEASE_ALL, nullptr, 0, "Release all") && ok;

    return ok ? 0 : 1;
}
