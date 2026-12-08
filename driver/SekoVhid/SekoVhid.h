/*
 * SekoVhid.h - shared declarations of the SekoVhid KMDF driver.
 *
 * Architecture (no mouclass/kbdclass hooks, no filter on real devices):
 *
 *   user-mode client --DeviceIoControl--> SekoVhid.sys (this KMDF driver, the "HID source")
 *                                              |
 *                                              | VhfReadReportSubmit (input reports)
 *                                              v
 *                                         vhf.sys (Microsoft Virtual HID Framework, lower filter)
 *                                              |
 *                                              v
 *                                   HID class driver -> kbdhid / mouhid -> Windows input stack
 *
 * VHF enumerates a child HID device described by our report descriptor; Windows then treats it like
 * any other HID keyboard + mouse.
 */
#pragma once

#include <ntddk.h>
#include <wdf.h>
#include <wdmsec.h>     /* SDDL_DEVOBJ_SYS_ALL_ADM_ALL (link wdmsec.lib) */
#include <hidport.h>    /* HID_XFER_PACKET */
#include <vhf.h>        /* VhfCreate / VhfStart / VhfReadReportSubmit / VhfDelete (link vhfkm.lib) */

#include "SekoVhidIoctl.h"

/* Report IDs of the composite descriptor (see Hid.c). */
#define SEKOVHID_REPORT_ID_KEYBOARD 0x01
#define SEKOVHID_REPORT_ID_MOUSE    0x02

/* A boot-protocol style keyboard report carries at most six non-modifier keys at once. */
#define SEKOVHID_MAX_KEYS 6

/*
 * Per-device state. Lives in the WDFDEVICE's context, so the framework allocates and frees it with
 * the device object: there is no pool allocation of our own that could leak.
 */
typedef struct _DEVICE_CONTEXT {
    VHFHANDLE   VhfHandle;      /* NULL until VhfCreate succeeds, NULL again after VhfDelete     */

    /*
     * StateLock guards everything below AND the VhfReadReportSubmit call that publishes it, so two
     * requests can never publish their reports out of order (e.g. an older "button down" report
     * after a newer "button up"). It is a spin lock because IOCTLs can arrive at DISPATCH_LEVEL;
     * VhfReadReportSubmit is callable at IRQL <= DISPATCH_LEVEL, so calling it under the lock is legal.
     */
    WDFSPINLOCK StateLock;
    UCHAR       MouseButtons;               /* SEKOVHID_BUTTON_* bits currently held        */
    UCHAR       KeyModifiers;               /* bit n = usage 0xE0 + n currently held        */
    UCHAR       Keys[SEKOVHID_MAX_KEYS];    /* non-modifier usages currently held, 0 = free */
} DEVICE_CONTEXT, *PDEVICE_CONTEXT;

WDF_DECLARE_CONTEXT_TYPE_WITH_NAME(DEVICE_CONTEXT, DeviceGetContext)

/* Driver.c */
DRIVER_INITIALIZE DriverEntry;
EVT_WDF_DRIVER_DEVICE_ADD SekoVhidEvtDeviceAdd;
EVT_WDF_OBJECT_CONTEXT_CLEANUP SekoVhidEvtDeviceCleanup;
EVT_WDF_FILE_CLEANUP SekoVhidEvtFileCleanup;

/* Queue.c */
NTSTATUS SekoVhidQueueInitialize(_In_ WDFDEVICE Device);
EVT_WDF_IO_QUEUE_IO_DEVICE_CONTROL SekoVhidEvtIoDeviceControl;

/* Hid.c */
extern const UCHAR  g_SekoVhidReportDescriptor[];
extern const USHORT g_SekoVhidReportDescriptorLength;

_IRQL_requires_max_(DISPATCH_LEVEL)
NTSTATUS SekoVhidMouseMove(_In_ PDEVICE_CONTEXT Context, _In_ LONG Dx, _In_ LONG Dy);

_IRQL_requires_max_(DISPATCH_LEVEL)
NTSTATUS SekoVhidMouseButton(_In_ PDEVICE_CONTEXT Context, _In_ UCHAR Buttons, _In_ UCHAR Action);

_IRQL_requires_max_(DISPATCH_LEVEL)
NTSTATUS SekoVhidKey(_In_ PDEVICE_CONTEXT Context, _In_ UCHAR Usage, _In_ UCHAR Action);

_IRQL_requires_max_(DISPATCH_LEVEL)
NTSTATUS SekoVhidReleaseAll(_In_ PDEVICE_CONTEXT Context);
