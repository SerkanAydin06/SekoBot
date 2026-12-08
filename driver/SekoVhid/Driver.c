/*
 * Driver.c - driver entry, device creation and teardown of SekoVhid.
 *
 * IRQL summary of this file: everything here runs at PASSIVE_LEVEL (DriverEntry, EvtDriverDeviceAdd,
 * object cleanup and file cleanup callbacks are always called at PASSIVE_LEVEL), so the code can be
 * paged and may call VhfCreate / VhfStart / VhfDelete(Wait = TRUE), which require PASSIVE_LEVEL.
 */
#include <initguid.h>   /* emits GUID_DEVINTERFACE_SEKOVHID's storage, in this file only */
#include "SekoVhid.h"

#ifdef ALLOC_PRAGMA
#pragma alloc_text(INIT, DriverEntry)
#pragma alloc_text(PAGE, SekoVhidEvtDeviceAdd)
#pragma alloc_text(PAGE, SekoVhidEvtDeviceCleanup)
#pragma alloc_text(PAGE, SekoVhidEvtFileCleanup)
#endif

_Use_decl_annotations_
NTSTATUS
DriverEntry(PDRIVER_OBJECT DriverObject, PUNICODE_STRING RegistryPath)
{
    WDF_DRIVER_CONFIG config;

    WDF_DRIVER_CONFIG_INIT(&config, SekoVhidEvtDeviceAdd);

    /* No driver-wide state: nothing to clean up on unload beyond what KMDF already does. */
    return WdfDriverCreate(DriverObject, RegistryPath, WDF_NO_OBJECT_ATTRIBUTES, &config, WDF_NO_HANDLE);
}

_Use_decl_annotations_
NTSTATUS
SekoVhidEvtDeviceAdd(WDFDRIVER Driver, PWDFDEVICE_INIT DeviceInit)
{
    NTSTATUS               status;
    WDF_OBJECT_ATTRIBUTES  attributes;
    WDF_FILEOBJECT_CONFIG  fileConfig;
    WDFDEVICE              device;
    PDEVICE_CONTEXT        context;
    VHF_CONFIG             vhfConfig;

    UNREFERENCED_PARAMETER(Driver);
    PAGED_CODE();

    /*
     * Access control. Whoever can open this device can type and click into ANY window, including
     * elevated ones, so a normal user must not be able to open it:
     *  - the SDDL allows only LocalSystem and Administrators (the INF sets the same descriptor, which
     *    wins for a PnP device; this is the fallback if the INF's value is missing);
     *  - FILE_DEVICE_SECURE_OPEN applies the check to every open, including "\Device\X\anything";
     *  - exclusive: one client handle at a time, so "release all on close" (EvtFileCleanup) can never
     *    release keys that a second client is still holding.
     */
    status = WdfDeviceInitAssignSDDLString(DeviceInit, &SDDL_DEVOBJ_SYS_ALL_ADM_ALL);
    if (!NT_SUCCESS(status)) {
        return status;
    }
    WdfDeviceInitSetCharacteristics(DeviceInit, FILE_DEVICE_SECURE_OPEN, TRUE);
    WdfDeviceInitSetExclusive(DeviceInit, TRUE);

    /*
     * When the client's handle is closed - normally or because the process crashed/was killed -
     * EvtFileCleanup releases everything it left pressed. Without this a crashed client would leave a
     * key or mouse button stuck down system-wide.
     */
    WDF_FILEOBJECT_CONFIG_INIT(&fileConfig, WDF_NO_EVENT_CALLBACK, WDF_NO_EVENT_CALLBACK, SekoVhidEvtFileCleanup);
    WdfDeviceInitSetFileObjectConfig(DeviceInit, &fileConfig, WDF_NO_OBJECT_ATTRIBUTES);

    WDF_OBJECT_ATTRIBUTES_INIT_CONTEXT_TYPE(&attributes, DEVICE_CONTEXT);
    attributes.EvtCleanupCallback = SekoVhidEvtDeviceCleanup;

    /* On success DeviceInit belongs to the framework; on failure the framework frees it. */
    status = WdfDeviceCreate(&DeviceInit, &attributes, &device);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    /* The context is zero-initialised by KMDF: VhfHandle == NULL, nothing pressed. */
    context = DeviceGetContext(device);

    /* Parent = device: the lock is deleted with the device, no explicit WdfObjectDelete needed. */
    WDF_OBJECT_ATTRIBUTES_INIT(&attributes);
    attributes.ParentObject = device;
    status = WdfSpinLockCreate(&attributes, &context->StateLock);
    if (!NT_SUCCESS(status)) {
        return status;  /* the framework deletes the half-built device; its cleanup copes with VhfHandle == NULL */
    }

    status = WdfDeviceCreateDeviceInterface(device, &GUID_DEVINTERFACE_SEKOVHID, NULL);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    status = SekoVhidQueueInitialize(device);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    /*
     * Create the virtual HID device. The descriptor is a static const array, so it outlives the VHF
     * handle by construction (no buffer lifetime to manage).
     *
     * EvtVhfReadyForNextReadReport is deliberately NOT set: VHF then runs in "buffered" mode and
     * copies every report passed to VhfReadReportSubmit, so the caller may pass a stack buffer.
     * No output/feature reports are declared, so no EvtVhfAsyncOperation* callbacks are needed.
     */
    VHF_CONFIG_INIT(&vhfConfig,
                    WdfDeviceWdmGetDeviceObject(device),
                    g_SekoVhidReportDescriptorLength,
                    (PUCHAR)g_SekoVhidReportDescriptor);

    status = VhfCreate(&vhfConfig, &context->VhfHandle);
    if (!NT_SUCCESS(status)) {
        context->VhfHandle = NULL;
        return status;
    }

    /* If VhfStart fails the device is torn down and EvtDeviceCleanup calls VhfDelete: no leak. */
    return VhfStart(context->VhfHandle);
}

_Use_decl_annotations_
VOID
SekoVhidEvtDeviceCleanup(WDFOBJECT DeviceObject)
{
    PDEVICE_CONTEXT context = DeviceGetContext((WDFDEVICE)DeviceObject);

    PAGED_CODE();

    /*
     * Runs at PASSIVE_LEVEL during device removal, after the framework has stopped and purged the
     * I/O queue and every client handle is closed, so no IOCTL can call VhfReadReportSubmit
     * concurrently. Wait = TRUE makes VhfDelete synchronous: when it returns,
     * VHF has removed the child HID device and will never touch our device object again.
     */
    if (context->VhfHandle != NULL) {
        VhfDelete(context->VhfHandle, TRUE);
        context->VhfHandle = NULL;
    }
}

_Use_decl_annotations_
VOID
SekoVhidEvtFileCleanup(WDFFILEOBJECT FileObject)
{
    PDEVICE_CONTEXT context = DeviceGetContext(WdfFileObjectGetDevice(FileObject));

    PAGED_CODE();

    /* Best effort: a failure here only means the HID device is already going away. */
    (VOID)SekoVhidReleaseAll(context);
}
