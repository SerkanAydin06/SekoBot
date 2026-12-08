/*
 * Queue.c - the IOCTL interface: validates each request and forwards it to Hid.c.
 *
 * IRQL: EvtIoDeviceControl can be called at IRQL <= DISPATCH_LEVEL (the default execution level),
 * so it is not pageable and does nothing that needs PASSIVE_LEVEL. METHOD_BUFFERED means the input
 * already sits in a non-paged system buffer, safe to read at DISPATCH_LEVEL.
 */
#include "SekoVhid.h"

#ifdef ALLOC_PRAGMA
#pragma alloc_text(PAGE, SekoVhidQueueInitialize)
#endif

_Use_decl_annotations_
NTSTATUS
SekoVhidQueueInitialize(WDFDEVICE Device)
{
    WDF_IO_QUEUE_CONFIG queueConfig;

    PAGED_CODE();

    /*
     * Sequential: requests are handled one at a time, in the order the client sent them, so a
     * "down" followed by "up" can never be reported as "up" then "down". The queue is a child of
     * the device, so the framework deletes it (and cancels/drains its requests) with the device.
     */
    WDF_IO_QUEUE_CONFIG_INIT_DEFAULT_QUEUE(&queueConfig, WdfIoQueueDispatchSequential);
    queueConfig.EvtIoDeviceControl = SekoVhidEvtIoDeviceControl;

    return WdfIoQueueCreate(Device, &queueConfig, WDF_NO_OBJECT_ATTRIBUTES, WDF_NO_HANDLE);
}

_Use_decl_annotations_
VOID
SekoVhidEvtIoDeviceControl(WDFQUEUE Queue, WDFREQUEST Request, size_t OutputBufferLength,
                           size_t InputBufferLength, ULONG IoControlCode)
{
    NTSTATUS        status;
    PVOID           buffer = NULL;
    PDEVICE_CONTEXT context = DeviceGetContext(WdfIoQueueGetDevice(Queue));

    UNREFERENCED_PARAMETER(OutputBufferLength);
    UNREFERENCED_PARAMETER(InputBufferLength); /* WdfRequestRetrieveInputBuffer checks the minimum size */

    switch (IoControlCode) {

    case IOCTL_SEKOVHID_MOUSE_MOVE: {
        SEKOVHID_MOUSE_MOVE move;
        status = WdfRequestRetrieveInputBuffer(Request, sizeof(move), &buffer, NULL);
        if (NT_SUCCESS(status)) {
            /* Copy out first: with METHOD_BUFFERED the same system buffer also serves as output. */
            RtlCopyMemory(&move, buffer, sizeof(move));
            status = SekoVhidMouseMove(context, move.Dx, move.Dy);
        }
        break;
    }

    case IOCTL_SEKOVHID_MOUSE_BUTTON: {
        SEKOVHID_MOUSE_BUTTON button;
        status = WdfRequestRetrieveInputBuffer(Request, sizeof(button), &buffer, NULL);
        if (NT_SUCCESS(status)) {
            RtlCopyMemory(&button, buffer, sizeof(button));
            status = SekoVhidMouseButton(context, button.Buttons, button.Action);
        }
        break;
    }

    case IOCTL_SEKOVHID_KEY: {
        SEKOVHID_KEY key;
        status = WdfRequestRetrieveInputBuffer(Request, sizeof(key), &buffer, NULL);
        if (NT_SUCCESS(status)) {
            RtlCopyMemory(&key, buffer, sizeof(key));
            status = SekoVhidKey(context, key.Usage, key.Action);
        }
        break;
    }

    case IOCTL_SEKOVHID_RELEASE_ALL:
        status = SekoVhidReleaseAll(context);
        break;

    default:
        status = STATUS_INVALID_DEVICE_REQUEST;
        break;
    }

    /*
     * Every path completes the request exactly once, with 0 bytes returned (no IOCTL has output).
     * Never leaving a request uncompleted is what keeps the client's handle closable and the device
     * removable.
     */
    WdfRequestCompleteWithInformation(Request, status, 0);
}
