/*
 * SekoVhidIoctl.h - the contract between the SekoVhid driver and user-mode clients.
 *
 * Shared by the kernel driver and by user-mode code, so it only uses types that exist in both
 * (UCHAR, LONG) and fixes the structure layout with pack(1) and C_ASSERT size checks: a client
 * built with a different compiler or packing still talks the same binary format.
 *
 * Every IOCTL is METHOD_BUFFERED (the I/O manager copies the input into a kernel buffer, so the
 * driver never touches user memory directly) and requires FILE_WRITE_ACCESS on the handle.
 */
#pragma once

#ifdef _KERNEL_MODE
#include <ntddk.h>
#else
#include <windows.h>
#include <winioctl.h>
#endif

#include <guiddef.h>

/*
 * Device interface class of SekoVhid. A client finds the device by enumerating this interface
 * (CM_Get_Device_Interface_List) instead of hard-coding a \\.\ symbolic link name.
 * Include <initguid.h> before this header in exactly one source file to emit the GUID's storage.
 */
// {D9530491-58AE-46A1-8CA8-92AA16205803}
DEFINE_GUID(GUID_DEVINTERFACE_SEKOVHID,
    0xd9530491, 0x58ae, 0x46a1, 0x8c, 0xa8, 0x92, 0xaa, 0x16, 0x20, 0x58, 0x03);

#define SEKOVHID_IOCTL(index) \
    CTL_CODE(FILE_DEVICE_UNKNOWN, 0x800 + (index), METHOD_BUFFERED, FILE_WRITE_ACCESS)

/* Input: SEKOVHID_MOUSE_MOVE. Moves the pointer relative to its position (mickeys, not pixels). */
#define IOCTL_SEKOVHID_MOUSE_MOVE    SEKOVHID_IOCTL(0)
/* Input: SEKOVHID_MOUSE_BUTTON. Presses, releases or clicks (press + release) mouse buttons. */
#define IOCTL_SEKOVHID_MOUSE_BUTTON  SEKOVHID_IOCTL(1)
/* Input: SEKOVHID_KEY. Presses, releases or taps (press + release) one keyboard key. */
#define IOCTL_SEKOVHID_KEY           SEKOVHID_IOCTL(2)
/* No input. Releases every mouse button and key this device holds down. */
#define IOCTL_SEKOVHID_RELEASE_ALL   SEKOVHID_IOCTL(3)

/* Largest |Dx| / |Dy| one MOUSE_MOVE accepts: the logical range of the HID report's 16-bit axes. */
#define SEKOVHID_MOUSE_MOVE_LIMIT    32767

/* Bits of SEKOVHID_MOUSE_BUTTON.Buttons (the same order as HID buttons 1..3). */
#define SEKOVHID_BUTTON_LEFT         0x01
#define SEKOVHID_BUTTON_RIGHT        0x02
#define SEKOVHID_BUTTON_MIDDLE       0x04
#define SEKOVHID_BUTTON_ALL          0x07

/* Values of the Action fields. */
#define SEKOVHID_ACTION_DOWN         0   /* press and keep holding                 */
#define SEKOVHID_ACTION_UP           1   /* release                                */
#define SEKOVHID_ACTION_CLICK        2   /* press, then release in the same call   */

#pragma pack(push, 1)

typedef struct _SEKOVHID_MOUSE_MOVE {
    LONG Dx;            /* + right, - left; |Dx| <= SEKOVHID_MOUSE_MOVE_LIMIT */
    LONG Dy;            /* + down,  - up;   |Dy| <= SEKOVHID_MOUSE_MOVE_LIMIT */
} SEKOVHID_MOUSE_MOVE, *PSEKOVHID_MOUSE_MOVE;

typedef struct _SEKOVHID_MOUSE_BUTTON {
    UCHAR Buttons;      /* one or more SEKOVHID_BUTTON_* bits */
    UCHAR Action;       /* SEKOVHID_ACTION_*                  */
} SEKOVHID_MOUSE_BUTTON, *PSEKOVHID_MOUSE_BUTTON;

typedef struct _SEKOVHID_KEY {
    /*
     * HID Keyboard/Keypad usage (USB HID Usage Tables, page 0x07), NOT a Windows virtual-key code:
     * 0x04 = A ... 0x1D = Z, 0x1E = 1 ... 0x27 = 0, 0x28 = Enter, 0x29 = Esc, 0x2C = Space,
     * 0xE0..0xE7 = Left Ctrl, Left Shift, Left Alt, Left GUI, Right Ctrl, Right Shift, Right Alt, Right GUI.
     * Accepted: 0x04..0x65 and 0xE0..0xE7.
     */
    UCHAR Usage;
    UCHAR Action;       /* SEKOVHID_ACTION_* */
} SEKOVHID_KEY, *PSEKOVHID_KEY;

#pragma pack(pop)

C_ASSERT(sizeof(SEKOVHID_MOUSE_MOVE) == 8);
C_ASSERT(sizeof(SEKOVHID_MOUSE_BUTTON) == 2);
C_ASSERT(sizeof(SEKOVHID_KEY) == 2);
