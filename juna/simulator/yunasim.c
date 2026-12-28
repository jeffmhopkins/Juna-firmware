// Runs the real yuna_voice.bin on an emulated Cortex-M7 (Unicorn) with a software model of the board around it.
// usage: yunasim fw.bin syms.txt script.txt out_prefix seconds [card.img|-] [flash.img]
#include <unicorn/unicorn.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <stdint.h>
#include <stdbool.h>
#define MHZ 400ull
#define MS (MHZ*1000)
#define CK(x) do{ uc_err e_=(x); if(e_){fprintf(stderr,"uc %s:%d %s\n",__FILE__,__LINE__,uc_strerror(e_));exit(2);} }while(0)
static uc_engine* uc; static uint64_t cyc, stop_at; static bool in_isr; static uint64_t isr_cyc;
static uint8_t flash[0x200000]; static uint8_t icnt[0x100000];           // instructions per block start, cached
static uint32_t regs[4][0x40000/1];                                       // register files by region
static double knob[5]={0,.5,.03,0,.04}; static int gate,clk_,shh,perf=0,card_in=1; static uint32_t jacks=0; static double noise=25;
static FILE *ff,*fa,*ft; static uint32_t nframes; static const char* errs[64]; static int nerr;
static void err(const char* s,uint32_t a){ static int n; if(n++<30) fprintf(stderr,"!! %.3f s: %s 0x%08X\n",cyc/(MS*1000.0),s,a); nerr++; }
static uint32_t rd32(uint32_t a){uint32_t v=0;uc_mem_read(uc,a,&v,4);return v;}
// symbols
typedef struct{char n[40];uint32_t a;}sym_t; static sym_t sy[20000]; static int nsy;
static uint32_t S(const char*n){for(int i=0;i<nsy;i++)if(!strcmp(sy[i].n,n))return sy[i].a; return 0;}
static uint32_t a_draw,a_draw_ret,a_poll,a_poll_ret,a_err,a_bg,a_bg_ret,a_scope,a_scope_ret; static uint64_t c_draw,c_poll,draw_max,draw_sum,draw_n,poll_gap_max,gap; static bool in_draw,in_poll,in_bg,in_scope; static uint64_t c_bg,c_scope,scope_max;
// ── register space ──
#define R(a) (*reg(a))
static uint32_t* reg(uint32_t a){ int k=a>=0xE0000000u?3:a>=0x58000000u?2:a>=0x50000000u?1:0; uint32_t b=k==3?0xE0000000u:k==2?0x58000000u:k==1?0x50000000u:0x40000000u;
  if(k==0&&a>=0x48000000u) return &regs[0][0x30000+((a-0x48000000u)&0x3FFFF)/4]; 
  if(k==0&&a>=0x40080000u) return &regs[0][0x20000+((a-0x40080000u)&0x3FFFF)/4];
  if(k==3&&a<0xE0010000u) return &regs[3][(a-b)/4]; return &regs[k][((a-b)&0xFFFFF)/4%0x40000]; }
// ── LCD ──
static uint8_t lcd[115200]; static uint32_t lcd_n; static uint8_t lcd_cmd; static uint32_t n_cmd; static bool bl,lcd_on; static uint32_t win[4]; static int argi;
static void frame_out(void){ nframes++; fwrite(lcd,1,115200,ff); fprintf(ft,"%.3f %d\n",cyc/(double)MS,bl); }
static void lcd_byte(uint8_t b){ const bool dc=(R(0x58020414)>>6)&1, cs=(R(0x58020414)>>4)&1; if(cs) err("LCD byte with CS high",b);
  if(!dc){ lcd_cmd=b; n_cmd++; argi=0; if(b==0x29) lcd_on=true; if(b==0x2C) lcd_n=0; return; }
  if(lcd_cmd==0x2C){ if(lcd_n<115200) lcd[lcd_n++]=b; else err("LCD frame overrun",lcd_n); if(lcd_n==115200){ frame_out(); lcd_n=115201; } } 
  else if(lcd_cmd==0x2A||lcd_cmd==0x2B){ win[argi++&3]=b; } }
// ── LCD DMA (DMA1 stream 1 -> SPI1) ──
static uint64_t ld_end; static uint32_t ld_src,ld_len; static uint8_t ld_copy[65536]; static uint8_t cleaned[0x90000/32]; static bool spi_eot;
static void dma_lcd_start(void){ const uint32_t cr=R(0x40020028); if(!(cr&1)||!(R(0x40013008)&(1<<15))||!(R(0x40013000)&(1<<9))) return; if(ld_end) return;
  ld_src=R(0x40020034); ld_len=R(0x4002002C)&0xFFFF; uc_mem_read(uc,ld_src,ld_copy,ld_len);
  if(ld_src<0x24000000u||ld_src+ld_len>0x24080000u){ if(ld_src<0x30000000u||ld_src>=0x30048000u) err("LCD DMA from unreachable memory",ld_src);}
  else for(uint32_t a=ld_src;a<ld_src+ld_len;a+=32) if(!cleaned[(a-0x24000000u)/32]){ err("LCD DMA of a line not cleaned from D-cache",a); break; }
  ld_end=cyc+ld_len*8ull*MHZ/50; }
// ── SAI DMA (stream 0) ──
static uint64_t sai_next; static int sai_half; static bool sai_on(void){ return (R(0x40020010)&1)&&(R(0x40015804)&(1<<16)); }
// ── SD card ──
static FILE* card; static uint32_t sd_sta, sd_left, sd_lba, sd_pos; static bool sd_app, sd_data; static uint8_t sd_buf[512]; static int sd_kind; static uint64_t sd_ready; static uint32_t sd_reads;
static void sd_fill(void){ if(sd_kind==0){ if(!card||fseeko(card,(off_t)sd_lba*512,SEEK_SET)||fread(sd_buf,1,512,card)!=512) memset(sd_buf,0,512); sd_lba++; } sd_pos=0; }
static void sd_cmd(uint32_t v){ const uint32_t c=v&63,arg=R(0x52007008); if(!(v&(1<<12))) return; uint32_t* r=&R(0x52007014); r[0]=0x900; R(0x52007010)=c; sd_sta&=~(4u|64u|128u);
  if(!card||!card_in){ sd_sta|= c==0?128u:4u; return; }
  sd_sta|= c==0?128u:64u; const bool app=sd_app; sd_app=false; sd_data=false;
  if(c==8){r[0]=0x1AA;} else if(c==55){sd_app=true;r[0]=0x120;} else if(app&&c==41){r[0]=0xC0FF8000u;R(0x52007010)=63;} else if(c==3){r[0]=0x12340500u;}
  else if(c==9){ r[0]=0x400E0032u; r[1]=0x5B590000u; r[2]=0x3B377F80u; r[3]=0x0A404001u; }      // CSD v2
  else if(app&&c==51){sd_kind=1;memset(sd_buf,0,512);sd_buf[0]=2;sd_buf[1]=0x35;sd_data=true;sd_pos=0;} else if(app&&c==13){sd_kind=2;memset(sd_buf,0,512);sd_data=true;sd_pos=0;}
  else if(c==6&&!app){sd_kind=3;memset(sd_buf,0,512);sd_data=true;sd_pos=0;} else if(c==17||c==18){sd_kind=0;sd_lba=arg;sd_fill();sd_data=true;sd_reads++;} else if(c==12){sd_left=0;sd_data=false;}
  if(sd_data){sd_left=R(0x52007028)&0x1FFFFFF; sd_sta&=~(0x100u|0x400u); sd_ready=cyc;} }
static uint32_t sd_rfifo(void){ if(!sd_left) return 0; uint32_t w; memcpy(&w,sd_buf+sd_pos,4); sd_pos+=4; sd_left=sd_left>4?sd_left-4:0; if(sd_pos>=512&&sd_left) sd_fill(); if(!sd_left) sd_sta|=0x500; 
  sd_ready+=4*MHZ*1000/12500; return w; }
static uint32_t sd_stat(void){ uint32_t s=sd_sta; if(sd_left){ s|=1<<12; if(cyc>=sd_ready){ if(sd_left>=32) s|=1<<15; } else s|= sd_left<32?0:1<<19; } else s|=1<<19; return s; }
// ── ADC ──
static const int adc_ch[5]={19,3,2,4,8}; static uint32_t rs=1; static uint32_t rnd(void){rs^=rs<<13;rs^=rs>>17;rs^=rs<<5;return rs;}
static uint32_t adc_val(uint32_t base){ if(base==0x58026000u) return 24000; const uint32_t ch=(R(base+0x30)>>6)&31; for(int i=0;i<5;i++) if(adc_ch[i]==(int)ch){ double v= i<4? (knob[i]*.96+.02)*65535 : knob[4]*65535; if(i<4&&knob[i]<=0)v=0; v+= (rnd()%1000/500.0-1)*noise; return v<0?0:v>65535?65535:(uint32_t)v; } return 0; }
// ── MMIO ──
static uint32_t* hist; static uint32_t a_con; static int want_mode=-1; static bool do_mode; 
static uint64_t io_r(uc_engine* u,uint64_t off,unsigned sz,void* base){ const uint32_t a=(uint32_t)((uintptr_t)base+off), w=a&~3u; uint32_t v=R(w);
  switch(w){
  case 0x58024400: v|= (v&1)<<2|(v&0x80)<<1|(v&0x1000)<<1|(v&0x10000)<<1|(v&0x01000000)<<1|(v&0x04000000)<<1|(v&0x10000000)<<1; break;        // RCC_CR ready bits
  case 0x58024410: v=(v&~0x38u)|(v&7)<<3; break;
  case 0x58024818: v|=1<<13; break; case 0x58024804: v|=1<<13; break; case 0x5802480C: v|=1<<26; break;           // PWR
  case 0x52002010: case 0x52002110: v=0; break; case 0x5200201C: v=0x406AAF0; break;
  case 0x58020C10: v=(gate?1:0)|(clk_?2:0)|(card_in?0:8)|(shh?0:16)|(perf?0:32); break;                          // GPIOD in
  case 0x58021810: v=0; for(int i=0;i<7;i++) if(jacks>>i&1) v|=1u<<(9+i); break;                                  // GPIOG
  case 0x58020410: v=(jacks>>7&1)<<9; break;
  case 0x40022000: case 0x58026000: v|=1|(1<<12)|0xE; break; case 0x40022040: case 0x58026040: v=adc_val(w-0x40); break;
  case 0x40022008: case 0x58026008: v&=~(0x80000000u|4u|2u|0x10u); break;
  case 0x40013014: v=0x2|0x1000|0x8|(1<<14); if(ld_end) v=0; if(spi_eot) v|=8; break;                             // SPI1 SR
  case 0x40015818: v=1<<16; break;                                                                                 // SAI SR
  case 0x40020014: if(sai_on()) v=256-(uint32_t)0; break;
  case 0x52007034: v=sd_stat(); break; case 0x52007080: v=sd_rfifo(); break;
  case 0x40080010: v=0x80000000u; break; case 0x40080040: v=0x4F54330Au; break; case 0x40080014: v=0; break; case 0x40080808: v=0; break;
  case 0x40080044: v=0; break; case 0x40080048: v=0x229FE1D0u; break; case 0x4008004C: v=0x0200D1E8u; break;
  case 0xE0001004: v=(uint32_t)(cyc+isr_cyc); break; case 0xE000ED00: v=0x411FC271u; break;
  case 0xE000E018: v=0; break; case 0xE000ED14: break;
  case 0x5C001000: v=0x20036450u; break;
  }
  if(w>=0x52007080&&w<0x520070C0&&w!=0x52007080) v=sd_rfifo();
  (void)u; return (v>>((a&3)*8))&(sz==4?0xFFFFFFFFu:sz==2?0xFFFFu:0xFFu); }
static void io_w(uc_engine* u,uint64_t off,unsigned sz,uint64_t val,void* base){ const uint32_t a=(uint32_t)((uintptr_t)base+off), w=a&~3u; uint32_t v=(uint32_t)val; (void)u;
  if(w==0x40013020){ for(unsigned i=0;i<sz;i++) lcd_byte((uint8_t)(v>>(8*i))); return; }
  if(sz!=4){ uint32_t m=(sz==2?0xFFFFu:0xFFu)<<((a&3)*8); v=(R(w)&~m)|((v<<((a&3)*8))&m); }
  if((w&0xFFFFC000u)==0x58020000u&&(w&0x3FF)==0x18){ uint32_t* o=&R((w&~0x3FFu)+0x14); *o=(*o&~(v>>16))|(v&0xFFFF); if((w&~0x3FFu)==0x58020400u) bl=*o>>8&1; return; }
  if((w&0xFFFFC000u)==0x58020000u&&(w&0x3FF)==0x14&&(w&~0x3FFu)==0x58020400u) bl=v>>8&1;
  switch(w){
  case 0x40020008: R(0x40020000)&=~v; return; case 0x4002000C: R(0x40020004)&=~v; return;
  case 0x40022000: case 0x58026000: return; case 0x40022008: case 0x58026008: if(v&2) v&=~3u; break;
  case 0x40013018: if(v&8) spi_eot=false; return;
  case 0x5200200C+0: case 0x5200210C: break;
  case 0x52002004: if(v==0xCDEF89ABu) R(0x5200200C)&=~1u; return; case 0x52002104: if(v==0xCDEF89ABu) R(0x5200210C)&=~1u; return;
  case 0x5200700C: R(w)=v; sd_cmd(v); return; case 0x52007038: sd_sta&=~v; return; case 0x5200702C: R(w)=v; return;
  case 0x40080010: v&=~(1u|0x30u); break; case 0x40080014: return;
  case 0xE000E100: case 0xE000E104: case 0xE000E108: case 0xE000E10C: case 0xE000E110: R(w)|=v; return;
  case 0xE000EF68: case 0xE000EF70: if(v>=0x24000000u&&v<0x24080000u) cleaned[(v-0x24000000u)/32]=1; return;    // clean / clean+invalidate by address
  case 0xE000ED0C: if(v&4){ fprintf(stderr,"%.3f s: system reset requested\n",cyc/(MS*1000.0)); stop_at=0; } return;
  case 0xE0001004: return;
  }
  R(w)=v;
  if(w==0x52002000+0x0C||w==0x52002100+0x0C){ if(v&2) CK(uc_mem_protect(uc,0x08000000,0x200000,UC_PROT_ALL)); else CK(uc_mem_protect(uc,0x08000000,0x200000,UC_PROT_READ|UC_PROT_EXEC)); if((v&(1<<7))&&(v&4)){ /* sector erase */ uint8_t ffs[0x20000]; memset(ffs,0xFF,sizeof ffs); uc_mem_write(uc,(w==0x5200200C?0x08000000u:0x08100000u)+((v>>8&7)*0x20000u),ffs,sizeof ffs); R(w)&=~(1u<<7);} }
  if(w==0x40020028||w==0x40013000||w==0x40013008) dma_lcd_start();
  if(w==0x40020028&&!(v&1)) ld_end=0;
}
static bool bad_mem(uc_engine* u,uc_mem_type t,uint64_t a,int sz,int64_t v,void* d){ uint32_t pc,lr,sp; (void)sz;(void)v;(void)d; uc_reg_read(u,UC_ARM_REG_PC,&pc);uc_reg_read(u,UC_ARM_REG_LR,&lr);uc_reg_read(u,UC_ARM_REG_SP,&sp);
  fprintf(stderr,"BAD ACCESS type %d addr 0x%08X pc 0x%08X lr 0x%08X sp 0x%08X at %.3f s\n",t,(uint32_t)a,pc,lr,sp,cyc/(MS*1000.0)); nerr++; return false; }
// ── time: every basic block adds its instruction count ──
static int count(uint32_t a,uint32_t sz){ int n=0; for(uint32_t i=0;i<sz;){ uint16_t h; memcpy(&h,flash+((a+i)&0x1FFFFF),2); i+=(h>>11)>=0x1D?4:2; n++; } return n; }
static void on_block(uc_engine* u,uint64_t addr,uint32_t sz,void* d){ (void)d; const uint32_t a=(uint32_t)addr; int n; const uint32_t k=(a-0x08000000u)>>1;
  if(k<sizeof icnt){ n=icnt[k]; if(!n||sz>250){ n=count(a,sz); if(sz<=250) icnt[k]=(uint8_t)n; } } else n=sz/3+1;
  if(in_isr){ isr_cyc+=n; cyc+=n; return; }
  cyc+=n;
  if(a==a_draw&&!in_draw){ in_draw=true; c_draw=c_poll=gap=0; uint32_t lr; uc_reg_read(u,UC_ARM_REG_LR,&lr); a_draw_ret=lr&~1u; }
  else if(in_draw&&!in_poll&&a==a_draw_ret){ in_draw=false; if(c_draw>draw_max) draw_max=c_draw; draw_sum+=c_draw; draw_n++; }
  if(in_draw){ if(a==a_poll&&!in_poll){ in_poll=true; if(gap>poll_gap_max) poll_gap_max=gap; gap=0; uint32_t lr; uc_reg_read(u,UC_ARM_REG_LR,&lr); a_poll_ret=lr&~1u; } else if(in_poll&&a==a_poll_ret) in_poll=false; if(in_poll) c_poll+=n; else { c_draw+=n; gap+=n; if(k<0x100000) hist[k]+=n; } }
  if(a==a_bg&&!in_bg){ in_bg=true; c_bg=0; uint32_t lr; uc_reg_read(u,UC_ARM_REG_LR,&lr); a_bg_ret=lr&~1u; } else if(in_bg&&a==a_bg_ret) in_bg=false; if(in_bg) c_bg+=n;
  if(a==a_scope&&!in_scope){ in_scope=true; c_scope=0; uint32_t lr; uc_reg_read(u,UC_ARM_REG_LR,&lr); a_scope_ret=lr&~1u; } else if(in_scope&&a==a_scope_ret){ in_scope=false; if(c_scope>scope_max) scope_max=c_scope; } if(in_scope) c_scope+=n;
  if(a==a_con&&want_mode>=0&&!ld_end&&!spi_eot){ do_mode=true; uc_emu_stop(u); return; }
  if(a==a_err){ err("Error_Handler / fault handler reached",a); uc_emu_stop(u); stop_at=0; }
  if(cyc>=stop_at) uc_emu_stop(u); }
static void isr(int vec,const char* nm){ uint32_t pm=0; uc_reg_read(uc,UC_ARM_REG_PRIMASK,&pm); (void)nm; const uint32_t h=vec<0?S("screen_apply"):rd32(0x08000000u+vec*4); uc_context* c; CK(uc_context_alloc(uc,&c)); CK(uc_context_save(uc,c));
  uint32_t sp; uc_reg_read(uc,UC_ARM_REG_SP,&sp); sp=(sp-0x70)&~7u; uint32_t lr=0x1FFE0001u; uc_reg_write(uc,UC_ARM_REG_SP,&sp); uc_reg_write(uc,UC_ARM_REG_LR,&lr);
  // an exception starts with a clean IT state (ARMv7-M B1.5.6); the context restore brings the old one back
  uint32_t xp=0; uc_reg_read(uc,UC_ARM_REG_XPSR,&xp); if(xp&0x0600FC00u){ static int n_it; if(n_it++<3) fprintf(stderr,"note: interrupt inside an IT block, xpsr %08X at %.3f s\n",xp,cyc/(MS*1000.0)); xp&=~0x0600FC00u; uc_reg_write(uc,UC_ARM_REG_XPSR,&xp); uc_reg_read(uc,UC_ARM_REG_XPSR,&xp); if(xp&0x0600FC00u){ fprintf(stderr,"could not clear IT\n"); nerr++; } }
  in_isr=true; uc_err e=uc_emu_start(uc,h|1,0x1FFE0000u,0,0); in_isr=false; if(e){ fprintf(stderr,"isr %d: %s\n",vec,uc_strerror(e)); nerr++; stop_at=0; }
  CK(uc_context_restore(uc,c)); uc_context_free(c); }
static bool nvic(int irq){ return R(0xE000E100u+4*(irq>>5))>>(irq&31)&1; }
typedef struct{double t;char k[12];int i;double v;}ev_t; static ev_t ev[4000]; static int nev;
int main(int c,char** v){ if(c<6) return 1; FILE* f=fopen(v[1],"rb"); memset(flash,0xFF,sizeof flash); if(c>7){FILE*g=fopen(v[7],"rb"); if(g){fread(flash,1,sizeof flash,g);fclose(g);memset(flash,0xFF,0xE0000);}} const size_t fl=fread(flash,1,0xE0000,f); fclose(f);
  f=fopen(v[2],"r"); while(nsy<20000&&fscanf(f,"%x %39s",&sy[nsy].a,sy[nsy].n)==2) nsy++; fclose(f);
  f=fopen(v[3],"r"); char ln[200]; while(fgets(ln,200,f)) if(ln[0]!='#'&&sscanf(ln,"%lf %11s %d %lf",&ev[nev].t,ev[nev].k,&ev[nev].i,&ev[nev].v)>=3) nev++; fclose(f);
  char p[300]; snprintf(p,300,"%s.frames",v[4]); ff=fopen(p,"wb"); snprintf(p,300,"%s.audio",v[4]); fa=fopen(p,"wb"); snprintf(p,300,"%s.times",v[4]); ft=fopen(p,"w"); const uint64_t end=(uint64_t)(atof(v[5])*1000*MS);
  if(c>6&&strcmp(v[6],"-")) card=fopen(v[6],"rb"); if(!card) card_in=0;
  hist=calloc(0x100000,4);
  a_draw=S("li_draw");a_poll=S("usb_poll");a_err=S("Error_Handler");a_con=S("console_poll");a_bg=S("li_background");a_scope=S("scope_step");
  CK(uc_open(UC_ARCH_ARM,UC_MODE_THUMB,&uc)); CK(uc_ctl_set_cpu_model(uc,UC_CPU_ARM_CORTEX_M7));
  CK(uc_mem_map(uc,0x08000000,0x200000,UC_PROT_READ|UC_PROT_EXEC)); CK(uc_mem_write(uc,0x08000000,flash,sizeof flash));
  CK(uc_mem_map(uc,0x20000000,0x20000,UC_PROT_READ|UC_PROT_WRITE)); CK(uc_mem_map(uc,0x24000000,0x80000,UC_PROT_READ|UC_PROT_WRITE)); CK(uc_mem_map(uc,0x30000000,0x48000,UC_PROT_READ|UC_PROT_WRITE)); CK(uc_mem_map(uc,0x38000000,0x10000,UC_PROT_READ|UC_PROT_WRITE));
  { uint8_t* j=malloc(0x80000); for(int i=0;i<0x80000;i++) j[i]=(uint8_t)rnd(); uc_mem_write(uc,0x20000000,j,0x18000); uc_mem_write(uc,0x24000000,j,0x80000); uc_mem_write(uc,0x30000000,j,0x48000); memset(j,0xC5,0x8000); uc_mem_write(uc,0x20018000,j,0x8000); free(j);} // RAM is junk at power-on; stack painted
  CK(uc_mem_map(uc,0x1FF00000,0x20000,UC_PROT_READ)); CK(uc_mem_map(uc,0x1FFE0000,0x1000,UC_PROT_READ|UC_PROT_EXEC)); { uint32_t uid[3]={0x11223344,0x55667788,0x99AABBCC}; uc_mem_write(uc,0x1FF1E800,uid,12); uint16_t cal=24000; uc_mem_write(uc,0x1FF1E860,&cal,2);} 
  static const struct{uint32_t a,n;} io[]={{0x40000000,0x30000},{0x40080000,0x40000},{0x48020000,0x4000},{0x50000000,0x4000},{0x51000000,0x100000},{0x52000000,0x10000},{0x58000000,0x30000},{0x5C001000,0x1000},{0xE0000000,0x10000}};
  for(unsigned i=0;i<sizeof io/sizeof io[0];i++) CK(uc_mmio_map(uc,io[i].a,io[i].n,io_r,(void*)(uintptr_t)io[i].a,io_w,(void*)(uintptr_t)io[i].a));
  R(0x5200200C)=R(0x5200210C)=1; R(0x5200201C)=0; R(0x58024400)=0x83; R(0x52002000)=7; R(0x40013000)=0;
  uc_hook h1,h2; CK(uc_hook_add(uc,&h1,UC_HOOK_BLOCK,on_block,NULL,1,0)); CK(uc_hook_add(uc,&h2,UC_HOOK_MEM_INVALID,bad_mem,NULL,1,0));
  uint32_t sp=rd32(0x08000000), pc=rd32(0x08000004); uc_reg_write(uc,UC_ARM_REG_SP,&sp); uint64_t tick=MS; int e=0; uint32_t s_cr=0; (void)s_cr;
  while(cyc<end){ uint64_t nx=end; if(tick<nx) nx=tick; if(sai_next&&sai_next<nx) nx=sai_next; if(ld_end&&ld_end<nx) nx=ld_end; if(nx>cyc+20000) { if(!ld_end) nx=cyc+20000<nx?cyc+20000:nx; } stop_at=nx;
    uc_err er=uc_emu_start(uc,pc|1,0xFFFFFFFE,0,0); uc_reg_read(uc,UC_ARM_REG_PC,&pc); if(er){ fprintf(stderr,"stopped: %s pc 0x%08X\n",uc_strerror(er),pc); nerr++; break; } if(!stop_at) break;
    if(do_mode){ do_mode=false; uint8_t b=(uint8_t)want_mode; want_mode=-1; uc_mem_write(uc,S("scr_mode"),&b,1); isr(-1,"screen_apply"); printf("%.3f s: mode -> %d, as the serial v key does\n",cyc/(MS*1000.0),b); }
    uint32_t pm; uc_reg_read(uc,UC_ARM_REG_PRIMASK,&pm); if(pm&1) continue;
    while(e<nev&&ev[e].t*MS<=cyc){ ev_t* q=&ev[e++]; if(!strcmp(q->k,"knob")) knob[q->i]=q->v; else if(!strcmp(q->k,"voct")) knob[4]=q->v/10; else if(!strcmp(q->k,"jack")) jacks=(jacks&~(1u<<q->i))|((q->v>0?1u:0u)<<q->i); else if(!strcmp(q->k,"gate")) {gate=q->i;} else if(!strcmp(q->k,"clk")) clk_=q->i; else if(!strcmp(q->k,"shh")) shh=q->i; else if(!strcmp(q->k,"perf")) perf=q->i; else if(!strcmp(q->k,"card")) card_in=q->i; else if(!strcmp(q->k,"noise")) noise=q->i; else if(!strcmp(q->k,"mode")) want_mode=q->i; else if(!strcmp(q->k,"poke")) { uint32_t a=S("scr_mode"); uint8_t b=(uint8_t)q->i; uc_mem_write(uc,a,&b,1);} }
    if(cyc>=tick){ tick+=MS; if((R(0xE000E010)&3)==3) isr(15,"systick"); }
    if(sai_on()&&!sai_next) sai_next=cyc+533333; if(sai_next&&cyc>=sai_next){ sai_next+=533333; const uint32_t b=R(0x4002001C); int32_t s[128]; uc_mem_read(uc,b+(sai_half?512:0),s,512); for(int i=0;i<64;i++){int16_t o=(int16_t)(s[2*i]>>16);fwrite(&o,2,1,fa);} R(0x40020000)|=sai_half?0x20:0x10; sai_half^=1; if(nvic(11)) isr(27,"dma1s0"); }
    if(ld_end&&cyc>=ld_end){ ld_end=0; uint8_t* now=malloc(ld_len); uc_mem_read(uc,ld_src,now,ld_len); if(memcmp(now,ld_copy,ld_len)) err("frame buffer changed while the LCD was reading it",ld_src); for(uint32_t i=0;i<ld_len;i++) lcd_byte(now[i]); free(now);
      if(ld_src>=0x24000000u&&ld_src<0x24080000u) memset(cleaned+(ld_src-0x24000000u)/32,0,ld_len/32);
      R(0x40020028)&=~1u; R(0x4002002C)=0; R(0x40020000)|=0x800; if(nvic(12)) isr(28,"dma1s1"); if(R(0x40013010)&8){ spi_eot=true; if(nvic(35)) isr(51,"spi1"); } }
  }
  if(getenv("HIST")){ FILE*h=fopen(getenv("HIST"),"w"); for(uint32_t i=0;i<0x100000;i++) if(hist[i]) fprintf(h,"0x%08x %u\n",0x08000000u+i*2,hist[i]); fclose(h);} 
  uint8_t st[0x8000]; uc_mem_read(uc,0x20018000,st,0x8000); int lo=0; while(lo<0x8000&&st[lo]==0xC5) lo++;
  printf("ran %.2f s; %u frames; %u sd reads; problems %d; last pc 0x%08X\n",cyc/(MS*1000.0),nframes,sd_reads,nerr,pc);
  printf("stack: deepest %d bytes\n",0x8000-lo);
  printf("li_draw: %lu calls, mean %.0f, max %lu instructions; longest stretch between control polls %lu; li_background %lu; scope_step max %lu\n",draw_n,draw_n?(double)draw_sum/draw_n:0,draw_max,poll_gap_max,c_bg,scope_max);
  printf("audio callback share of instructions: %.1f%%\n",100.0*isr_cyc/cyc);
  if(c>7){ uc_mem_read(uc,0x08000000,flash,sizeof flash); FILE*g=fopen(v[7],"wb"); fwrite(flash,1,sizeof flash,g); fclose(g);} (void)errs; (void)fl; return nerr!=0; }
