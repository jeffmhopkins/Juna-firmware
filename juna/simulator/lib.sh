run(){ # name fw syms secs card flashsrc
 cp $6 $1.img; timeout 600 ./yunasim $2 $3 $1.txt $1 $4 $5 $1.img > $1.log 2>&1; }
syms(){ arm-none-eabi-nm $1 | awk 'NF==3{print $1,substr($3,1,38)}' > $2; }
P=$(python3 -c 'import unicorn,os;print(os.path.dirname(unicorn.__file__))')   # pip install unicorn
export ELF=${ELF:-../../build/yuna_voice.elf}
bsim(){ gcc -O2 -I$P/include yunasim.c $P/lib/libunicorn.so.2 -Wl,-rpath,$P/lib -o yunasim 2>&1 | grep error; }
bbench(){ gcc -O2 -I$P/include voicebench.c $P/lib/libunicorn.so.2 -Wl,-rpath,$P/lib -o voicebench 2>&1 | grep error; }
prof(){ python3 - $1 $2 <<'X'
import os,sys,subprocess,collections
r=[l.split() for l in open(sys.argv[1])]; o=subprocess.run(['arm-none-eabi-addr2line','-e',os.environ['ELF'],'-i','-f']+[a for a,_ in r],capture_output=True,text=True)
# first (innermost) line only: use -a to delimit
o=subprocess.run(['arm-none-eabi-addr2line','-a','-f','-i','-e',os.environ['ELF']]+[a for a,_ in r],capture_output=True,text=True).stdout.splitlines()
c=collections.Counter(); outer=collections.Counter(); i=0; n=dict((int(a,16),int(b)) for a,b in r); cur=None; first=True
g=[]
for l in o:
    if l.startswith('0x'): g.append([int(l,16)])
    else: g[-1].append(l)
f=int(sys.argv[2])
for e in g:
    c[e[1]+' '+e[2].split('/')[-1]]+=n[e[0]]; outer[' < '.join(e[1::2])]+=n[e[0]]
for k,v in outer.most_common(22): print(f'{v/f:9.0f} {k}')
X
}
