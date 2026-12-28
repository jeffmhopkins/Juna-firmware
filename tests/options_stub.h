// What options.c needs from the application, for options_test.c.
#include "menu.h"
#include "ytext.h"
#include <stdio.h>
#include <string.h>
extern struct { uint8_t jacks; } st;
extern menu_t menu;
extern bool shushed;
extern uint8_t scr_mode;
extern const char* const kScrName[SCR_N];
extern float vib_x, glide_x;
void vibrato_set(float x); void glide_set(float x); void vib_step(void); void glide_step(void); void vib_text(char* b); void glide_text(char* b);
void voice_set_vibrato_rate(float hz); void voice_set_glide_always(bool on); void voice_set_tail(float mul); void voice_set_clock_chord(bool whole); void voice_set_babble(int amount);
void settings_prefs(uint8_t v[SET_NPREFS]); bool settings_save_prefs(const uint8_t v[SET_NPREFS]);
extern const menu_def_t menu_def;
int option_row(int slot); void option_step(int row); void options_load(void); void options_save(void); void menu_show(uint8_t* fb);
