// The SHH button and the menu it opens. One button does it all: a tap mutes her; held 2 s it opens the menu. In the
// menu a tap moves on and a hold picks. No HAL in here, so tests/menu_test.c compiles it on the host; controls.c feeds
// it the button and acts on what it returns, screen.c puts the picture on the screen.
#pragma once
#include <stdint.h>
#include <stdbool.h>

#define MENU_OPEN_MS   2000u    // SHH held this long opens the menu
#define MENU_PICK_MS    700u    // ... and in the menu this long picks
#define MENU_IDLE_MS  10000u    // nothing touched this long: the menu closes
#define MENU_LATE_MS    500u    // a tap this soon after that was meant for the menu: it does not mute
#define MENU_BOUNCE_MS   30u
#define MENU_MAX         24     // items at most

typedef enum { MK_SCREEN, MK_VALUE, MK_EXIT } menu_kind_t;       // a list of screen modes, a value to step through, close
typedef struct { const char* name; menu_kind_t kind; } menu_item_t;
typedef struct { const menu_item_t* item; uint8_t n; const char* const* screens; uint8_t n_screens; } menu_def_t;
enum { MP_LIST = 0, MP_SCREEN, MP_VALUE };                       // the pages
typedef enum { ME_NONE = 0, ME_MUTE, ME_OPEN, ME_CLOSE,
               ME_SCREEN,                                        // `row` is the chosen mode, and the menu has closed
               ME_STEP } menu_ev_t;                              // `item` goes one step on
typedef struct {
  bool open, down, used;                                         // down: SHH, debounced; used: this press has done its job
  bool idled, late;                                              // it closed by itself; this press came right after that
  uint8_t page, row, item;                                       // row: marked in the list or the modes; item: whose page it is
  uint32_t edge_t, down_t, touch_t, idle_t;
} menu_t;

menu_ev_t menu_button(menu_t* m, const menu_def_t* d, bool shh, uint32_t now, bool can_open, uint8_t screen);   // every loop
void menu_swallow(menu_t* m, bool shh, uint32_t now);            // the power-on hold: follow the button, do nothing
void menu_point(menu_t* m, int item, uint32_t now);              // a knob set this item's value: show it
void menu_close(menu_t* m);
uint8_t menu_code(float x);                                      // a setting 0..1 as a byte for the settings log (never 0) ...
float menu_decode(uint8_t c);                                    // ... and back

// `value`: the marked item's value as text (the mode's name for MK_SCREEN); `hint`: a line under it on its own page, or NULL
void menu_draw(uint8_t* fb, const menu_t* m, const menu_def_t* d, const char* value, const char* hint);
// a title, a big value (one or two rows) and a list with row `sel` marked (six rows at a time); also the power-on menu
void menu_page(uint8_t* fb, const char* title, const char* big, const char* const* rows, int n, int sel);
void menu_hint(uint8_t* fb, int y, const char* s);
