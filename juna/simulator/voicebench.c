// Calls voice_process() from the real firmware image on an emulated Cortex-M7, block by block, with scripted controls.
// usage: voicebench fw.bin syms.txt scenario out.raw [trace.txt]
//   scenario lines: "nblocks harm pitch voice vowel voct jacks gate_period gate_len clk_period babble" (periods in samples, 0 = none)
//   out.raw: 32-bit mono, 48 kHz. V=1 prints each line's load. trace.txt: what the busiest block ran, for cycles.py
#include <unicorn/unicorn.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#define CK(x) do{ uc_err e_=(x); if(e_){fprintf(stderr,"uc %d %s\n",__LINE__,uc_strerror(e_));exit(2);} }while(0)
static uc_engine* uc; static uint8_t flash[0x100000]; static uint16_t ic[0x80000]; static uint64_t n; static uint32_t idr;
static struct{uint32_t a; uint16_t s;} tr[400000], best[400000]; static int nt; static int keep;
typedef struct{char n[40];uint32_t a;}sym_t; static sym_t sy[20000]; static int nsy;
static uint32_t S(const char*q){for(int i=0;i<nsy;i++)if(!strcmp(sy[i].n,q))return sy[i].a; return 0;}
static void blk(uc_engine*u,uint64_t ad,uint32_t sz,void*d){ const uint32_t a=(uint32_t)ad-0x08000000u; if(a>=0x100000) return; int c=0;
  for(uint32_t i=0;i<sz;){ uint16_t h; memcpy(&h,flash+a+i,2); i+=(h>>11)>=0x1D?4:2; c++; } n+=c; if(keep&&nt<400000){tr[nt].a=(uint32_t)ad;tr[nt++].s=(uint16_t)sz;} }
static uint32_t gper,glen,cper,jacks; static uint32_t samp;
static uint64_t rd(uc_engine*u,uint64_t o,unsigned s,void*b){ return (uintptr_t)b==0x58020000u&&(o&~3u)==0xC10?idr:0; }   // GPIOD: GATE and CLOCK, changed once a block
static void wr(uc_engine*u,uint64_t o,unsigned s,uint64_t v,void*b){}
static void call(uint32_t f,uint32_t r0,uint32_t r1){ uint32_t sp=0x2001FF00,lr=0x1FFE0001u; uc_reg_write(uc,UC_ARM_REG_SP,&sp);uc_reg_write(uc,UC_ARM_REG_LR,&lr);uc_reg_write(uc,UC_ARM_REG_R0,&r0);uc_reg_write(uc,UC_ARM_REG_R1,&r1); CK(uc_emu_start(uc,f|1,0x1FFE0000u,0,0)); }
int main(int c,char**v){ FILE*f=fopen(v[1],"rb"); memset(flash,0xFF,sizeof flash); size_t fl=fread(flash,1,sizeof flash,f); (void)fl; fclose(f);
  f=fopen(v[2],"r"); while(nsy<20000&&fscanf(f,"%x %39s",&sy[nsy].a,sy[nsy].n)==2) nsy++; fclose(f);
  CK(uc_open(UC_ARCH_ARM,UC_MODE_THUMB,&uc)); CK(uc_ctl_set_cpu_model(uc,UC_CPU_ARM_CORTEX_M7));
  CK(uc_mem_map(uc,0x08000000,0x100000,UC_PROT_READ|UC_PROT_EXEC)); CK(uc_mem_write(uc,0x08000000,flash,sizeof flash));
  CK(uc_mem_map(uc,0x20000000,0x20000,3)); CK(uc_mem_map(uc,0x24000000,0x80000,3)); CK(uc_mem_map(uc,0x1FFE0000,0x1000,5));
  CK(uc_mmio_map(uc,0x58020000,0x4000,rd,(void*)0x58020000u,wr,0)); CK(uc_mmio_map(uc,0xE0000000,0x10000,rd,(void*)0xE0000000u,wr,0));
  uint32_t a=S("_sdata"),e=S("_edata"),si=S("_sidata"); CK(uc_mem_write(uc,a,flash+(si-0x08000000u),e-a));   // .bss is zero already
  for(uint32_t p=S("__init_array_start");p<S("__init_array_end");p+=4){ uint32_t q; memcpy(&q,flash+(p-0x08000000u),4); call(q&~1u,0,0); }
  float sr=48000; CK(uc_reg_write(uc,UC_ARM_REG_S0,&sr)); call(S("voice_init"),0,0); call(S("voice_set_mode"),1,0);
  uc_hook h; const uint32_t K=0x2407F000u,O=0x2407E000u; FILE*sc=fopen(v[3],"r"),*o=fopen(v[4],"wb"); keep=c>5; double worst=0; char ln[200]; int nb=0,bn=0;
  CK(uc_hook_add(uc,&h,UC_HOOK_BLOCK,blk,0,1,0)); uint64_t tot=0; int seg=0; int last_b=0;
  while(fgets(ln,200,sc)){ int blocks,b=0; float k[5]; if(sscanf(ln,"%d %f %f %f %f %f %u %u %u %u %d",&blocks,k,k+1,k+2,k+3,k+4,&jacks,&gper,&glen,&cper,&b)<10) continue;
    uint64_t smax=0,ssum=0; if(b!=last_b&&S("voice_set_babble")){ call(S("voice_set_babble"),b,0); last_b=b; }
    for(int q=0;q<blocks;q++,nb++){ CK(uc_mem_write(uc,K,k,20)); call(S("voice_set_controls"),K,jacks);
      idr=(gper&&(samp%gper)<glen?1:0)|(cper&&(samp%cper)<cper/2?2:0); samp+=64; n=0; nt=0; call(S("voice_process"),O,64); if(n>smax) smax=n; ssum+=n;
      if((double)n>worst){ worst=n; if(keep){ memcpy(best,tr,sizeof(tr[0])*nt); bn=nt; } }
      int32_t s[128]; uc_mem_read(uc,O,s,512); for(int i=0;i<64;i++) fwrite(&s[2*i],4,1,o); }
    tot+=ssum; if(getenv("V")) printf("%d max %lu mean %lu :: %s",seg,smax,ssum/blocks,ln); seg++; }
  fclose(o); printf("worst block %.0f instructions, mean %.0f, %d blocks\n",worst,(double)tot/nb,nb);
  if(c>5){ f=fopen(v[5],"w"); for(int i=0;i<bn;i++) fprintf(f,"%08x %u\n",best[i].a,best[i].s); fclose(f);} return 0; }
