#include "menu.h"
#include "ytext.h"
#include <stdio.h>
#include <math.h>

#define ROWS      6             // list rows on the screen

void menu_close(menu_t* m) { m->open = false; m->page = MP_LIST; m->row = m->item = 0; m->used = true; }   // (used: a press
                                                                 // that is still down does not go on to mute)

static menu_ev_t pick(menu_t* m, const menu_def_t* d, uint8_t screen) {   // a hold, in the open menu
  if (m->page == MP_SCREEN) { m->open = false; m->page = MP_LIST; return ME_SCREEN; }
  if (m->page == MP_VALUE) { m->page = MP_LIST; m->row = m->item; return ME_NONE; }
  m->item = m->row;
  const menu_kind_t k = d->item[m->item].kind;
  if (k == MK_EXIT) { menu_close(m); return ME_CLOSE; }
  if (k == MK_SCREEN) { m->page = MP_SCREEN; m->row = screen; } else m->page = MP_VALUE;
  return ME_NONE;
}
static menu_ev_t tap(menu_t* m, const menu_def_t* d) {
  if (!m->open) return m->late ? ME_NONE : ME_MUTE;
  if (m->page == MP_VALUE) return ME_STEP;
  m->row = (uint8_t)(m->row + 1 < (m->page == MP_SCREEN ? d->n_screens : d->n) ? m->row + 1 : 0);
  return ME_NONE;
}

menu_ev_t menu_button(menu_t* m, const menu_def_t* d, bool shh, uint32_t now, bool can_open, uint8_t screen) {
  if (shh != m->down && now - m->edge_t > MENU_BOUNCE_MS) {
    m->edge_t = m->touch_t = now; m->down = shh;
    if (shh) { m->down_t = now; m->used = false; m->late = m->idled && now - m->idle_t < MENU_LATE_MS; m->idled = false; }
    else if (!m->used) return tap(m, d);
  }
  if (m->down && shh && !m->used && now - m->down_t >= (m->open ? MENU_PICK_MS : MENU_OPEN_MS)) {
    m->used = true; m->touch_t = now;
    if (!m->open && !can_open) return ME_NONE;                   // a computer has the card and the screen: the hold does nothing
    if (m->open) return pick(m, d, screen);
    menu_close(m); m->open = true;
    return ME_OPEN;
  }
  if (m->open && !m->down && now - m->touch_t > MENU_IDLE_MS) { menu_close(m); m->idled = true; m->idle_t = now; return ME_CLOSE; }
  return ME_NONE;
}
void menu_swallow(menu_t* m, bool shh, uint32_t now) { m->down = shh; m->used = true; m->edge_t = now; }
void menu_point(menu_t* m, int item, uint32_t now) {
  m->touch_t = now;
  if (m->page == MP_VALUE && m->item == item) return;
  m->page = MP_LIST; m->row = m->item = (uint8_t)item;
}

uint8_t menu_code(float x) { return (uint8_t)(1.5f + 253.f * fminf(fmaxf(x, 0.f), 1.f)); }
float menu_decode(uint8_t c) { return c < 1 ? 0.f : c > 254 ? 1.f : (float)(c - 1) * (1.f / 253.f); }

// ── the picture: the same look as the power-on menu. The chosen row is marked with ">", not by colour alone. ──
static void centre(uint8_t* fb, int y, int font, uint16_t c, const char* s) { yt_aa(fb, (YT_W - yt_aa_w(s, font)) / 2, y, font, c, s, 256); }
void menu_hint(uint8_t* fb, int y, const char* s) { centre(fb, y, YT_AA12, YT_GREY, s); }
void menu_page(uint8_t* fb, const char* title, const char* big, const char* const* rows, int n, int sel) {
  yt_fill(fb, YT_BLACK);
  centre(fb, 8, YT_AA12, YT_GREY, title);
  char w[3][YT_MAXCOLS + 1];
  const int nw = yt_wrap(big, 14, w, 3);
  for (int r = 0; r < nw && r < 2; r++) centre(fb, 34 + r * 34, YT_AA16, YT_WHITE, w[r]);
  const int show = n < ROWS ? n : ROWS;                          // a longer list scrolls, with a bar at the side
  int top = sel - ROWS / 2; if (top > n - show) top = n - show; if (top < 0) top = 0;
  for (int i = 0; i < show; i++) {
    const int k = top + i;
    char b[32]; snprintf(b, sizeof b, "%s %s", k == sel ? ">" : " ", rows[k]);
    yt_aa(fb, 18, 96 + i * 19, YT_AA12, k == sel ? YT_WHITE : YT_GREY, b, 256);
  }
  if (n > show) { yt_rect(fb, 232, 98, 3, show * 19, YT_DKGREY); yt_rect(fb, 232, 98 + top * show * 19 / n, 3, show * show * 19 / n, YT_GREY); }
}
void menu_draw(uint8_t* fb, const menu_t* m, const menu_def_t* d, const char* value, const char* hint) {
  if (m->page == MP_VALUE) {
    char t[YT_MAXCOLS + 1]; int i = 0;
    for (const char* s = d->item[m->item].name; s[i] && i < YT_MAXCOLS; i++) t[i] = (char)(s[i] >= 'a' && s[i] <= 'z' ? s[i] - 32 : s[i]);
    t[i] = 0;
    menu_page(fb, t, value, NULL, 0, 0);
    if (hint) menu_hint(fb, 108, hint);
    menu_hint(fb, 178, "tap to change");
    menu_hint(fb, 210, "hold when done");
    return;
  }
  const char* rows[MENU_MAX];
  const bool modes = m->page == MP_SCREEN;
  const int n = modes ? d->n_screens : d->n < MENU_MAX ? d->n : MENU_MAX;
  for (int i = 0; i < n && !modes; i++) rows[i] = d->item[i].name;
  menu_page(fb, modes ? "SCREEN" : "JUNA MENU", modes ? d->screens[m->row] : value, modes ? d->screens : rows, n, m->row);
  menu_hint(fb, 214, "tap next, hold pick");
}
