// PARDUS's USB board: a USB keyboard and mouse driven by lines on the board's own serial line.
//
//   ?          -> "HID-OK 1" (who is there; a plain word, nothing of the program's)
//   k D U      key with HID usage U down (D = 1) or up (D = 0)
//   m X Y      mouse to X, Y (0..32767 over the screen)
//   b B D      mouse button B (0 left, 1 right, 2 middle) down (D = 1) or up (D = 0)
//   r          everything let go
//   h          still there (nothing else)
//
// Every change is sent as its own report, in order (a key down and up a moment later are never merged into nothing).
// Nothing heard for a while with something held, or PARDUS gone (the serial line closed): everything let go, so no key
// stays pressed when PARDUS stops or crashes.
#include <stdbool.h>
#include <stdint.h>
#include <string.h>
#include "pico/stdlib.h"
#include "tusb.h"
#include "usb_descriptors.h"

#define SILENT_RELEASE_MS 3000
#define QUEUE_SIZE 128

typedef struct
{
    uint8_t id;
    uint8_t length;
    uint8_t data[8];
} report_t;

static report_t queue[QUEUE_SIZE];
static uint16_t head, tail;

static uint8_t modifiers;
static uint8_t keys[6];
static uint8_t buttons;
static uint16_t mouse_x = 16384, mouse_y = 16384;
static uint32_t heard_at;
static bool was_connected;

static bool anything_held(void)
{
    if (modifiers || buttons)
        return true;
    for (int i = 0; i < 6; i++)
        if (keys[i])
            return true;
    return false;
}

static void push(uint8_t id, const uint8_t *data, uint8_t length)
{
    uint16_t next = (uint16_t)((head + 1) % QUEUE_SIZE);
    if (next == tail)
        tail = (uint16_t)((tail + 1) % QUEUE_SIZE); // full: the oldest dropped (never seen in use)
    queue[head].id = id;
    queue[head].length = length;
    memcpy(queue[head].data, data, length);
    head = next;
}

static void push_keyboard(void)
{
    uint8_t data[8] = {modifiers, 0, keys[0], keys[1], keys[2], keys[3], keys[4], keys[5]};
    push(REPORT_ID_KEYBOARD, data, 8);
}

static void push_mouse(void)
{
    uint8_t data[5] = {buttons, (uint8_t)(mouse_x & 0xff), (uint8_t)(mouse_x >> 8), (uint8_t)(mouse_y & 0xff), (uint8_t)(mouse_y >> 8)};
    push(REPORT_ID_MOUSE, data, 5);
}

static void key(uint8_t usage, bool down)
{
    if (usage >= 0xE0 && usage <= 0xE7)
    {
        uint8_t bit = (uint8_t)(1u << (usage - 0xE0));
        modifiers = down ? (uint8_t)(modifiers | bit) : (uint8_t)(modifiers & ~bit);
        push_keyboard();
        return;
    }
    if (usage == 0)
        return;
    int at = -1, free_at = -1;
    for (int i = 0; i < 6; i++)
    {
        if (keys[i] == usage)
            at = i;
        if (keys[i] == 0 && free_at < 0)
            free_at = i;
    }
    if (down)
    {
        if (at >= 0)
            return;
        if (free_at < 0)
            return; // six keys held already
        keys[free_at] = usage;
    }
    else
    {
        if (at < 0)
            return;
        keys[at] = 0;
    }
    push_keyboard();
}

static void release_all(void)
{
    if (modifiers || keys[0] || keys[1] || keys[2] || keys[3] || keys[4] || keys[5])
    {
        modifiers = 0;
        memset(keys, 0, sizeof(keys));
        push_keyboard();
    }
    if (buttons)
    {
        buttons = 0;
        push_mouse();
    }
}

// The numbers after the command letter, at most `most` of them: how many were read.
static int numbers(const char *s, long *out, int most)
{
    int n = 0;
    while (*s && n < most)
    {
        while (*s == ' ')
            s++;
        if (*s < '0' || *s > '9')
            break;
        long value = 0;
        while (*s >= '0' && *s <= '9')
            value = value * 10 + (*s++ - '0');
        out[n++] = value;
    }
    return n;
}

static void command(const char *line)
{
    long v[2];
    switch (line[0])
    {
    case '?':
        tud_cdc_write_str("HID-OK 1\n");
        tud_cdc_write_flush();
        break;
    case 'k':
        if (numbers(line + 1, v, 2) == 2 && v[1] > 0 && v[1] < 256)
            key((uint8_t)v[1], v[0] != 0);
        break;
    case 'm':
        if (numbers(line + 1, v, 2) == 2)
        {
            mouse_x = (uint16_t)(v[0] > 32767 ? 32767 : v[0]);
            mouse_y = (uint16_t)(v[1] > 32767 ? 32767 : v[1]);
            push_mouse();
        }
        break;
    case 'b':
        if (numbers(line + 1, v, 2) == 2 && v[0] >= 0 && v[0] <= 2)
        {
            uint8_t bit = (uint8_t)(1u << v[0]);
            uint8_t now = v[1] ? (uint8_t)(buttons | bit) : (uint8_t)(buttons & ~bit);
            if (now != buttons)
            {
                buttons = now;
                push_mouse();
            }
        }
        break;
    case 'r':
        release_all();
        break;
    default:
        break; // 'h' and anything unknown: only heard
    }
}

static char line[64];
static uint8_t line_length;

static void read_serial(void)
{
    while (tud_cdc_available())
    {
        char c;
        if (tud_cdc_read(&c, 1) != 1)
            break;
        heard_at = to_ms_since_boot(get_absolute_time());
        if (c == '\n' || c == '\r')
        {
            if (line_length > 0)
            {
                line[line_length] = 0;
                command(line);
                line_length = 0;
            }
        }
        else if (line_length < sizeof(line) - 1)
            line[line_length++] = c;
        else
            line_length = 0; // too long: not a command of ours
    }
}

static void send_reports(void)
{
    if (head == tail || !tud_hid_ready())
        return;
    report_t *r = &queue[tail];
    if (tud_hid_report(r->id, r->data, r->length))
        tail = (uint16_t)((tail + 1) % QUEUE_SIZE);
}

int main(void)
{
    tusb_init();
    while (true)
    {
        tud_task();
        bool connected = tud_cdc_connected();
        if (connected)
            read_serial();
        uint32_t now = to_ms_since_boot(get_absolute_time());
        if ((was_connected && !connected) || (anything_held() && now - heard_at > SILENT_RELEASE_MS))
            release_all();
        was_connected = connected;
        // The computer asleep: a key pressed wakes it (not wanted); reports wait.
        if (!tud_suspended())
            send_reports();
    }
}
