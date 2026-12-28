# Cycles of one audio block traced by voicebench, by llvm-mca's Cortex-M7 model. python3 cycles.py yuna_voice.elf trace.txt
# Straight-line model: caches always hit; a branch that goes elsewhere than last time costs 8 cycles more.
import bisect,re,subprocess,sys
BLOCK=400_000_000*64//48000                                   # cycles from one block to the next
elf,trace=sys.argv[1:3]
ins={}
for l in subprocess.run(['arm-none-eabi-objdump','-d','--no-show-raw-insn',elf],capture_output=True,text=True).stdout.splitlines():
    m=re.match(r'\s*([0-9a-f]+):\t(\S+)\s*(.*)',l)
    if m: ins[int(m[1],16)]=(m[2],re.sub(r'[;@].*|<.*?>','',m[3]).strip())
order=sorted(ins)
blocks=[(int(a,16),int(n)) for a,n in map(str.split,open(trace))]
CC='eq|ne|cs|cc|mi|pl|vs|vc|hi|ls|ge|lt|gt|le'
COND=re.compile(rf'(v?mov|add|sub|v?ldr|v?str|vadd|vsub|v?mul|vneg|and|orr|cmp|mvn|rsb|vmla|vfma|lsl|asr|lsr|eor|bic|vcmpe|vmrs|vcvt|vmls|vabs|vfms|vfnms|vfnma|ldrb|strb|ldrh|strh|pop|push)(?:{CC})(\.\S+)?$')
def plain(op,ar):                                             # what the assembler and the model accept, at the same cost
    op=op.replace('.n','').replace('.w','')
    if re.match(rf'(b|bl|blx|bx|cbz|cbnz)({CC})?$',op) or re.match(r'it[te]{0,3}$',op) or op in ('vmrs','udf','.word','.short'): return 'nop'
    if op.startswith(('pop','ldm')) and 'pc' in ar: return 'ldr r4, [sp]'
    ar=re.sub(r'\bpc\b','r7',ar)
    m=COND.match(op)
    if m: op=m[1]+(m[2] or '')
    if op.startswith('vmov') and '#' in ar: ar=ar.split('#')[0]+'#1.0'
    if op.startswith('vcmp'): return 'vmov r7, '+ar.split(',')[0].replace('d','s')
    return f'{op} {ar}'
asm=[]; last={}; miss=0
for q,(a,n) in enumerate(blocks):
    i=bisect.bisect_left(order,a)
    while i<len(order) and order[i]<a+n: asm.append(plain(*ins[order[i]])); i+=1
    to=blocks[q+1][0] if q+1<len(blocks) else 0
    miss+=a in last and last[a]!=to; last[a]=to
total=unknown=0
for k in range(0,len(asm),4000):
    part=asm[k:k+4000]
    while True:
        r=subprocess.run(['llvm-mca','-mtriple=thumbv7em-none-eabihf','-mcpu=cortex-m7','-iterations=1','-all-stats=0','-all-views=0','-summary-view'],
                         input='.syntax unified\n.thumb\n'+'\n'.join(part)+'\n',capture_output=True,text=True)
        bad={int(x)-3 for x in re.findall(r'<stdin>:(\d+):\d+: error',r.stderr)}
        u=re.search(r'unsupported instruction.*?instruction:\s+(\S+)',r.stderr,re.S)
        if u: bad|={i for i,l in enumerate(part) if l.split()[0]==u[1]}
        if not bad: break
        for i in bad: part[i]='nop'
        unknown+=len(bad)
    total+=int(re.search(r'Total Cycles:\s+(\d+)',r.stdout)[1])
c=total+8*miss
print(f'{len(asm)} instructions ({unknown} not modelled), about {c} cycles = {100*c/BLOCK:.0f} % of the time there is')
