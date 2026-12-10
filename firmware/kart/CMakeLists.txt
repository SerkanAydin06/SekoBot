cmake_minimum_required(VERSION 3.13)

# The USB board's program (RP2040: Raspberry Pi Pico, Waveshare RP2040-Zero): a USB keyboard and mouse that
# PARDUS drives over the board's own serial line. Built by the CI (see .github/workflows/build-windows.yml).
include(${PICO_SDK_PATH}/pico_sdk_init.cmake)

project(kart C CXX ASM)
set(CMAKE_C_STANDARD 11)
pico_sdk_init()

add_executable(kart main.c usb_descriptors.c)
target_include_directories(kart PRIVATE ${CMAKE_CURRENT_LIST_DIR})
target_link_libraries(kart PRIVATE pico_stdlib pico_unique_id tinyusb_device tinyusb_board)
pico_enable_stdio_usb(kart 0)
pico_enable_stdio_uart(kart 0)
pico_add_extra_outputs(kart)
