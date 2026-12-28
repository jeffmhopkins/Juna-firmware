// The firmware's settings.c on a flash image file: settings_check flash.img [sN screen | pN menu | nN / mN many saves | uN update state | swap] ... [show]
#define _GNU_SOURCE
#include "board.h"
#include "ytext.h"
#include "yupd.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>
void settings_load(void); uint8_t settings_screen(void); bool settings_save_screen(uint8_t m);
void settings_upd_get(yupd_state_t* u); bool settings_upd_save(const yupd_state_t* u);
void settings_prefs(uint8_t v[20]); bool settings_save_prefs(const uint8_t v[20]);
FLASH_TypeDef g_flash_regs;
static uint8_t* const F = (uint8_t*)0x08000000;
HAL_StatusTypeDef HAL_FLASH_Unlock(void) { return HAL_OK; }
HAL_StatusTypeDef HAL_FLASH_Lock(void) { return HAL_OK; }
HAL_StatusTypeDef HAL_FLASHEx_Erase(FLASH_EraseInitTypeDef* e, uint32_t* bad) { memset(F + (e->Banks == FLASH_BANK_1 ? 0 : 0x100000) + e->Sector * 0x20000, 0xFF, 0x20000); *bad = ~0u; return HAL_OK; }
HAL_StatusTypeDef HAL_FLASH_Program(uint32_t t, uint32_t a, uintptr_t d) {
  (void)t; for (int i = 0; i < 32; i++) if (F[a - 0x08000000 + i] != 0xFF) { fprintf(stderr, "programmed twice\n"); exit(2); }
  memcpy(F + (a - 0x08000000), (void*)d, 32); return HAL_OK;
}
static void must(bool ok) { if (!ok) exit(3); }
int main(int c, char** v) {
  if (mmap(F, 0x200000, PROT_READ | PROT_WRITE, MAP_PRIVATE | MAP_ANONYMOUS | MAP_FIXED_NOREPLACE, -1, 0) != F) return 4;
  FILE* f = fopen(v[1], "rb"); if (!f || fread(F, 1, 0x200000, f) != 0x200000) return 5;
  fclose(f); settings_load();
  for (int i = 2; i < c; i++) {
    const int n = atoi(v[i] + 1); uint8_t p[20]; settings_prefs(p);
    if (!strcmp(v[i], "show")) {
      yupd_state_t u; settings_upd_get(&u); printf("%d ", settings_screen());
      for (int k = 0; k < 20; k++) printf("%s%02X", k ? "-" : "", p[k]);
      printf(" upd %u %u %u %u\n", (unsigned)u.pending, (unsigned)u.tries, (unsigned)u.failed, (unsigned)u.attempts);
    } else if (!strcmp(v[i], "swap")) { static uint8_t t[0x100000]; memcpy(t, F, sizeof t); memcpy(F, F + 0x100000, sizeof t); memcpy(F + 0x100000, t, sizeof t);
      static uint8_t fw[0xE0000]; memcpy(fw, F + 0x100000, sizeof fw); memcpy(F + 0x100000, F, sizeof fw); memcpy(F, fw, sizeof fw);   // (the same firmware in front)
    } else if (v[i][0] == 's') must(settings_save_screen((uint8_t)n));
    else if (v[i][0] == 'p') { for (int k = 1; k < 9; k++) p[k] = (uint8_t)(n + k); must(settings_save_prefs(p)); }
    else if (v[i][0] == 'n') { for (int k = 0; k < n; k++) must(settings_save_screen((uint8_t)(k % 5 + (k % 5 == settings_screen())))); }
    else if (v[i][0] == 'm') { for (int k = 0; k < n; k++) { p[3] = (uint8_t)k; p[4] ^= 1; must(settings_save_prefs(p)); } }
    else if (v[i][0] == 'u') { yupd_state_t u = {0}; u.failed = (uint32_t)n; must(settings_upd_save(&u)); }
    settings_load();
  }
  f = fopen(v[1], "wb"); if (!f || fwrite(F, 1, 0x200000, f) != 0x200000) return 6;
  return fclose(f);
}
