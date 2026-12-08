/*
 * Hid.c - the HID report descriptor of the virtual keyboard + mouse and the code that turns
 * commands into HID input reports and hands them to VHF.
 *
 * IRQL: every function here can run at DISPATCH_LEVEL (it is called from EvtIoDeviceControl and
 * under a spin lock), so this file is NOT pageable, it allocates nothing, and it only calls
 * functions that are legal at DISPATCH_LEVEL (WdfSpinLockAcquire/Release, VhfReadReportSubmit).
 */
#include "SekoVhid.h"

/*
 * One HID device, two top-level collections. Windows splits them into a keyboard (handled by
 * kbdhid.sys) and a mouse (mouhid.sys). Report IDs tell the two input reports apart.
 *
 * Report ID 1 - keyboard, 9 bytes: [id][modifier bits][reserved][key1..key6]
 * Report ID 2 - mouse,    7 bytes: [id][buttons][X lo][X hi][Y lo][Y hi][wheel]
 */
const UCHAR g_SekoVhidReportDescriptor[] = {
    /* ---------------- Keyboard ---------------- */
    0x05, 0x01,         /* Usage Page (Generic Desktop)                   */
    0x09, 0x06,         /* Usage (Keyboard)                               */
    0xA1, 0x01,         /* Collection (Application)                       */
    0x85, SEKOVHID_REPORT_ID_KEYBOARD, /* Report ID (1)                   */
    0x05, 0x07,         /*   Usage Page (Keyboard/Keypad)                 */
    0x19, 0xE0,         /*   Usage Minimum (Left Control)                 */
    0x29, 0xE7,         /*   Usage Maximum (Right GUI)                    */
    0x15, 0x00,         /*   Logical Minimum (0)                          */
    0x25, 0x01,         /*   Logical Maximum (1)                          */
    0x75, 0x01,         /*   Report Size (1)                              */
    0x95, 0x08,         /*   Report Count (8)                             */
    0x81, 0x02,         /*   Input (Data, Variable, Absolute) - modifiers */
    0x75, 0x08,         /*   Report Size (8)                              */
    0x95, 0x01,         /*   Report Count (1)                             */
    0x81, 0x01,         /*   Input (Constant) - reserved byte             */
    0x05, 0x07,         /*   Usage Page (Keyboard/Keypad)                 */
    0x19, 0x00,         /*   Usage Minimum (0)                            */
    0x29, 0x65,         /*   Usage Maximum (0x65, Application)            */
    0x15, 0x00,         /*   Logical Minimum (0)                          */
    0x25, 0x65,         /*   Logical Maximum (0x65)                       */
    0x75, 0x08,         /*   Report Size (8)                              */
    0x95, SEKOVHID_MAX_KEYS, /* Report Count (6)                          */
    0x81, 0x00,         /*   Input (Data, Array) - pressed key usages     */
    0xC0,               /* End Collection                                 */

    /* ---------------- Mouse ---------------- */
    0x05, 0x01,         /* Usage Page (Generic Desktop)                   */
    0x09, 0x02,         /* Usage (Mouse)                                  */
    0xA1, 0x01,         /* Collection (Application)                       */
    0x85, SEKOVHID_REPORT_ID_MOUSE, /* Report ID (2)                      */
    0x09, 0x01,         /*   Usage (Pointer)                              */
    0xA1, 0x00,         /*   Collection (Physical)                        */
    0x05, 0x09,         /*     Usage Page (Button)                        */
    0x19, 0x01,         /*     Usage Minimum (Button 1 = left)            */
    0x29, 0x03,         /*     Usage Maximum (Button 3 = middle)          */
    0x15, 0x00,         /*     Logical Minimum (0)                        */
    0x25, 0x01,         /*     Logical Maximum (1)                        */
    0x75, 0x01,         /*     Report Size (1)                            */
    0x95, 0x03,         /*     Report Count (3)                           */
    0x81, 0x02,         /*     Input (Data, Variable, Absolute) - buttons */
    0x75, 0x05,         /*     Report Size (5)                            */
    0x95, 0x01,         /*     Report Count (1)                           */
    0x81, 0x01,         /*     Input (Constant) - padding to a byte       */
    0x05, 0x01,         /*     Usage Page (Generic Desktop)               */
    0x09, 0x30,         /*     Usage (X)                                  */
    0x09, 0x31,         /*     Usage (Y)                                  */
    0x16, 0x01, 0x80,   /*     Logical Minimum (-32767)                   */
    0x26, 0xFF, 0x7F,   /*     Logical Maximum (32767)                    */
    0x75, 0x10,         /*     Report Size (16)                           */
    0x95, 0x02,         /*     Report Count (2)                           */
    0x81, 0x06,         /*     Input (Data, Variable, Relative) - X, Y    */
    0x09, 0x38,         /*     Usage (Wheel)                              */
    0x15, 0x81,         /*     Logical Minimum (-127)                     */
    0x25, 0x7F,         /*     Logical Maximum (127)                      */
    0x75, 0x08,         /*     Report Size (8)                            */
    0x95, 0x01,         /*     Report Count (1)                           */
    0x81, 0x06,         /*     Input (Data, Variable, Relative) - wheel   */
    0xC0,               /*   End Collection                               */
    0xC0                /* End Collection                                 */
};

const USHORT g_SekoVhidReportDescriptorLength = (USHORT)sizeof(g_SekoVhidReportDescriptor);

/* In-memory layout of the two input reports; must match the descriptor above byte for byte. */
#pragma pack(push, 1)
typedef struct _KEYBOARD_INPUT_REPORT {
    UCHAR ReportId;                 /* SEKOVHID_REPORT_ID_KEYBOARD */
    UCHAR Modifiers;
    UCHAR Reserved;
    UCHAR Keys[SEKOVHID_MAX_KEYS];
} KEYBOARD_INPUT_REPORT;

typedef struct _MOUSE_INPUT_REPORT {
    UCHAR ReportId;                 /* SEKOVHID_REPORT_ID_MOUSE */
    UCHAR Buttons;
    SHORT X;                        /* little-endian, as HID requires */
    SHORT Y;
    CHAR  Wheel;
} MOUSE_INPUT_REPORT;
#pragma pack(pop)

C_ASSERT(sizeof(KEYBOARD_INPUT_REPORT) == 9);
C_ASSERT(sizeof(MOUSE_INPUT_REPORT) == 7);

/*
 * Hands one input report to VHF. Caller holds StateLock (IRQL == DISPATCH_LEVEL).
 * The buffer may live on the stack: VHF runs in buffered mode and copies it before returning.
 * The first byte of the buffer is the report ID, as HID requires when report IDs are used.
 */
_Requires_lock_held_(Context->StateLock)
_IRQL_requires_max_(DISPATCH_LEVEL)
static NTSTATUS
SubmitReport(_In_ PDEVICE_CONTEXT Context, _In_reads_bytes_(Length) PVOID Report, _In_ ULONG Length)
{
    HID_XFER_PACKET packet;

    if (Context->VhfHandle == NULL) {
        return STATUS_DEVICE_NOT_READY;
    }

    packet.reportBuffer    = (PUCHAR)Report;
    packet.reportBufferLen = Length;
    packet.reportId        = ((PUCHAR)Report)[0];

    return VhfReadReportSubmit(Context->VhfHandle, &packet);
}

_Requires_lock_held_(Context->StateLock)
_IRQL_requires_max_(DISPATCH_LEVEL)
static NTSTATUS
SubmitMouse(_In_ PDEVICE_CONTEXT Context, _In_ SHORT Dx, _In_ SHORT Dy)
{
    MOUSE_INPUT_REPORT report;

    RtlZeroMemory(&report, sizeof(report));
    report.ReportId = SEKOVHID_REPORT_ID_MOUSE;
    report.Buttons  = Context->MouseButtons;   /* every report carries the held buttons */
    report.X        = Dx;
    report.Y        = Dy;
    return SubmitReport(Context, &report, sizeof(report));
}

_Requires_lock_held_(Context->StateLock)
_IRQL_requires_max_(DISPATCH_LEVEL)
static NTSTATUS
SubmitKeyboard(_In_ PDEVICE_CONTEXT Context)
{
    KEYBOARD_INPUT_REPORT report;

    RtlZeroMemory(&report, sizeof(report));
    report.ReportId  = SEKOVHID_REPORT_ID_KEYBOARD;
    report.Modifiers = Context->KeyModifiers;
    RtlCopyMemory(report.Keys, Context->Keys, sizeof(report.Keys));
    return SubmitReport(Context, &report, sizeof(report));
}

_Use_decl_annotations_
NTSTATUS
SekoVhidMouseMove(PDEVICE_CONTEXT Context, LONG Dx, LONG Dy)
{
    NTSTATUS status;

    /* Validated by the caller too; checked again so this function is safe on its own. */
    if (Dx < -SEKOVHID_MOUSE_MOVE_LIMIT || Dx > SEKOVHID_MOUSE_MOVE_LIMIT ||
        Dy < -SEKOVHID_MOUSE_MOVE_LIMIT || Dy > SEKOVHID_MOUSE_MOVE_LIMIT) {
        return STATUS_INVALID_PARAMETER;
    }

    WdfSpinLockAcquire(Context->StateLock);
    status = SubmitMouse(Context, (SHORT)Dx, (SHORT)Dy);
    WdfSpinLockRelease(Context->StateLock);
    return status;
}

_Use_decl_annotations_
NTSTATUS
SekoVhidMouseButton(PDEVICE_CONTEXT Context, UCHAR Buttons, UCHAR Action)
{
    NTSTATUS status;

    if (Buttons == 0 || (Buttons & ~SEKOVHID_BUTTON_ALL) != 0 || Action > SEKOVHID_ACTION_CLICK) {
        return STATUS_INVALID_PARAMETER;
    }

    WdfSpinLockAcquire(Context->StateLock);

    if (Action == SEKOVHID_ACTION_UP) {
        Context->MouseButtons &= (UCHAR)~Buttons;
        status = SubmitMouse(Context, 0, 0);
    } else {
        Context->MouseButtons |= Buttons;
        status = SubmitMouse(Context, 0, 0);

        /*
         * CLICK: the release report is queued right behind the press. Both reach the input stack as
         * two separate events; we cannot sleep between them here (DISPATCH_LEVEL). A client that
         * needs a visible hold time sends DOWN, waits in user mode, then sends UP.
         */
        if (Action == SEKOVHID_ACTION_CLICK) {
            Context->MouseButtons &= (UCHAR)~Buttons;
            if (NT_SUCCESS(status)) {
                status = SubmitMouse(Context, 0, 0);
            } else {
                /* Press failed: still try to publish the released state so nothing sticks. */
                (VOID)SubmitMouse(Context, 0, 0);
            }
        }
    }

    WdfSpinLockRelease(Context->StateLock);
    return status;
}

/* TRUE for the usages SEKOVHID_KEY accepts (see SekoVhidIoctl.h). */
static BOOLEAN
IsSupportedKeyUsage(_In_ UCHAR Usage)
{
    return (Usage >= 0x04 && Usage <= 0x65) || (Usage >= 0xE0 && Usage <= 0xE7);
}

/* Adds (Down = TRUE) or removes a key in the held-key state. Caller holds StateLock. */
_Requires_lock_held_(Context->StateLock)
static NTSTATUS
UpdateKeyState(_In_ PDEVICE_CONTEXT Context, _In_ UCHAR Usage, _In_ BOOLEAN Down)
{
    ULONG i;
    ULONG freeSlot = SEKOVHID_MAX_KEYS;

    if (Usage >= 0xE0) {
        UCHAR bit = (UCHAR)(1u << (Usage - 0xE0));
        if (Down) {
            Context->KeyModifiers |= bit;
        } else {
            Context->KeyModifiers &= (UCHAR)~bit;
        }
        return STATUS_SUCCESS;
    }

    for (i = 0; i < SEKOVHID_MAX_KEYS; i++) {
        if (Context->Keys[i] == Usage) {
            if (!Down) {
                Context->Keys[i] = 0;
            }
            return STATUS_SUCCESS;          /* already held (Down) or now released (Up) */
        }
        if (Context->Keys[i] == 0 && freeSlot == SEKOVHID_MAX_KEYS) {
            freeSlot = i;
        }
    }

    if (!Down) {
        return STATUS_SUCCESS;              /* releasing a key that was not held: nothing to do */
    }
    if (freeSlot == SEKOVHID_MAX_KEYS) {
        return STATUS_INSUFFICIENT_RESOURCES; /* six keys already held (HID rollover limit) */
    }
    Context->Keys[freeSlot] = Usage;
    return STATUS_SUCCESS;
}

_Use_decl_annotations_
NTSTATUS
SekoVhidKey(PDEVICE_CONTEXT Context, UCHAR Usage, UCHAR Action)
{
    NTSTATUS status;

    if (!IsSupportedKeyUsage(Usage) || Action > SEKOVHID_ACTION_CLICK) {
        return STATUS_INVALID_PARAMETER;
    }

    WdfSpinLockAcquire(Context->StateLock);

    status = UpdateKeyState(Context, Usage, (BOOLEAN)(Action != SEKOVHID_ACTION_UP));
    if (NT_SUCCESS(status)) {
        status = SubmitKeyboard(Context);

        if (Action == SEKOVHID_ACTION_CLICK) {
            /* Same as a mouse click: release right after the press, never leave the key held. */
            NTSTATUS releaseStatus;
            (VOID)UpdateKeyState(Context, Usage, FALSE);
            releaseStatus = SubmitKeyboard(Context);
            if (NT_SUCCESS(status)) {
                status = releaseStatus;
            }
        }
    }

    WdfSpinLockRelease(Context->StateLock);
    return status;
}

_Use_decl_annotations_
NTSTATUS
SekoVhidReleaseAll(PDEVICE_CONTEXT Context)
{
    NTSTATUS mouseStatus;
    NTSTATUS keyboardStatus;

    WdfSpinLockAcquire(Context->StateLock);

    Context->MouseButtons = 0;
    Context->KeyModifiers = 0;
    RtlZeroMemory(Context->Keys, sizeof(Context->Keys));

    /* Publish both empty reports even if one fails, so as much as possible is released. */
    mouseStatus    = SubmitMouse(Context, 0, 0);
    keyboardStatus = SubmitKeyboard(Context);

    WdfSpinLockRelease(Context->StateLock);

    return NT_SUCCESS(mouseStatus) ? keyboardStatus : mouseStatus;
}
