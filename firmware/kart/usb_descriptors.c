// The board on USB: one serial line (PARDUS's orders) and one HID interface with a keyboard and an absolute mouse.
#include <string.h>
#include "tusb.h"
#include "pico/unique_id.h"
#include "usb_descriptors.h"

#define USB_VID 0x2E8A
#define USB_PID 0x5044
#define USB_BCD 0x0200

tusb_desc_device_t const desc_device = {
    .bLength = sizeof(tusb_desc_device_t),
    .bDescriptorType = TUSB_DESC_DEVICE,
    .bcdUSB = USB_BCD,
    // Interface Association: the serial line's two interfaces seen as one function.
    .bDeviceClass = TUSB_CLASS_MISC,
    .bDeviceSubClass = MISC_SUBCLASS_COMMON,
    .bDeviceProtocol = MISC_PROTOCOL_IAD,
    .bMaxPacketSize0 = CFG_TUD_ENDPOINT0_SIZE,
    .idVendor = USB_VID,
    .idProduct = USB_PID,
    .bcdDevice = 0x0100,
    .iManufacturer = 0x01,
    .iProduct = 0x02,
    .iSerialNumber = 0x03,
    .bNumConfigurations = 0x01,
};

uint8_t const *tud_descriptor_device_cb(void)
{
    return (uint8_t const *)&desc_device;
}

// Keyboard (report 1) and a mouse with absolute X/Y, 0..32767 over the screen (report 2): buttons, X, Y.
#define TUD_HID_REPORT_DESC_ABSOLUTE_MOUSE(...)                                                  \
    HID_USAGE_PAGE(HID_USAGE_PAGE_DESKTOP),                                                      \
    HID_USAGE(HID_USAGE_DESKTOP_MOUSE),                                                          \
    HID_COLLECTION(HID_COLLECTION_APPLICATION),                                                  \
        __VA_ARGS__                                                                              \
        HID_USAGE(HID_USAGE_DESKTOP_POINTER),                                                    \
        HID_COLLECTION(HID_COLLECTION_PHYSICAL),                                                 \
            HID_USAGE_PAGE(HID_USAGE_PAGE_BUTTON),                                               \
            HID_USAGE_MIN(1), HID_USAGE_MAX(3),                                                  \
            HID_LOGICAL_MIN(0), HID_LOGICAL_MAX(1),                                              \
            HID_REPORT_COUNT(3), HID_REPORT_SIZE(1),                                             \
            HID_INPUT(HID_DATA | HID_VARIABLE | HID_ABSOLUTE),                                   \
            HID_REPORT_COUNT(1), HID_REPORT_SIZE(5),                                             \
            HID_INPUT(HID_CONSTANT),                                                             \
            HID_USAGE_PAGE(HID_USAGE_PAGE_DESKTOP),                                              \
            HID_USAGE(HID_USAGE_DESKTOP_X), HID_USAGE(HID_USAGE_DESKTOP_Y),                      \
            HID_LOGICAL_MIN(0), HID_LOGICAL_MAX_N(32767, 2),                                     \
            HID_REPORT_SIZE(16), HID_REPORT_COUNT(2),                                            \
            HID_INPUT(HID_DATA | HID_VARIABLE | HID_ABSOLUTE),                                   \
        HID_COLLECTION_END,                                                                      \
    HID_COLLECTION_END

uint8_t const desc_hid_report[] = {
    TUD_HID_REPORT_DESC_KEYBOARD(HID_REPORT_ID(REPORT_ID_KEYBOARD)),
    TUD_HID_REPORT_DESC_ABSOLUTE_MOUSE(HID_REPORT_ID(REPORT_ID_MOUSE)),
};

uint8_t const *tud_hid_descriptor_report_cb(uint8_t instance)
{
    (void)instance;
    return desc_hid_report;
}

enum
{
    ITF_NUM_CDC = 0,
    ITF_NUM_CDC_DATA,
    ITF_NUM_HID,
    ITF_NUM_TOTAL
};

#define EPNUM_CDC_NOTIF 0x81
#define EPNUM_CDC_OUT 0x02
#define EPNUM_CDC_IN 0x82
#define EPNUM_HID 0x83

#define CONFIG_TOTAL_LEN (TUD_CONFIG_DESC_LEN + TUD_CDC_DESC_LEN + TUD_HID_DESC_LEN)

uint8_t const desc_configuration[] = {
    TUD_CONFIG_DESCRIPTOR(1, ITF_NUM_TOTAL, 0, CONFIG_TOTAL_LEN, 0x00, 100),
    TUD_CDC_DESCRIPTOR(ITF_NUM_CDC, 4, EPNUM_CDC_NOTIF, 8, EPNUM_CDC_OUT, EPNUM_CDC_IN, 64),
    TUD_HID_DESCRIPTOR(ITF_NUM_HID, 5, HID_ITF_PROTOCOL_NONE, sizeof(desc_hid_report), EPNUM_HID, CFG_TUD_HID_EP_BUFSIZE, 1),
};

uint8_t const *tud_descriptor_configuration_cb(uint8_t index)
{
    (void)index;
    return desc_configuration;
}

static char serial[2 * PICO_UNIQUE_BOARD_ID_SIZE_BYTES + 1];

static char const *string_desc_arr[] = {
    (const char[]){0x09, 0x04}, // English
    // Plain names, nothing of the program's (seen in the device list; the user 2026-12-11: "adları değiştir").
    "Generic",
    "USB Input Device",
    serial,
    "Serial",
    "Keyboard Mouse",
};

static uint16_t _desc_str[33];

uint16_t const *tud_descriptor_string_cb(uint8_t index, uint16_t langid)
{
    (void)langid;
    uint8_t count;
    if (index == 0)
    {
        memcpy(&_desc_str[1], string_desc_arr[0], 2);
        count = 1;
    }
    else
    {
        if (index >= sizeof(string_desc_arr) / sizeof(string_desc_arr[0]))
            return NULL;
        if (index == 3 && serial[0] == 0)
            pico_get_unique_board_id_string(serial, sizeof(serial));
        const char *str = string_desc_arr[index];
        count = (uint8_t)strlen(str);
        if (count > 31)
            count = 31;
        for (uint8_t i = 0; i < count; i++)
            _desc_str[1 + i] = str[i];
    }
    _desc_str[0] = (uint16_t)((TUSB_DESC_STRING << 8) | (2 * count + 2));
    return _desc_str;
}

uint16_t tud_hid_get_report_cb(uint8_t instance, uint8_t report_id, hid_report_type_t report_type, uint8_t *buffer, uint16_t reqlen)
{
    (void)instance;
    (void)report_id;
    (void)report_type;
    (void)buffer;
    (void)reqlen;
    return 0;
}

void tud_hid_set_report_cb(uint8_t instance, uint8_t report_id, hid_report_type_t report_type, uint8_t const *buffer, uint16_t bufsize)
{
    (void)instance;
    (void)report_id;
    (void)report_type;
    (void)buffer;
    (void)bufsize;
}
