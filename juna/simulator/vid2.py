import numpy as np,sys,subprocess,json
from PIL import Image,ImageDraw,ImageFont
import glob
fnt=[f for f in glob.glob('/usr/share/fonts/**/*.ttf',recursive=True) if 'Sans' in f and 'Bold' in f and 'Oblique' not in f and 'Italic' not in f][0]
F=ImageFont.truetype(fnt,38); J=json.load(open('demo.json')); caps=J['caps']; ct=np.array([c[0]/1000 for c in caps])
def strip(s,on):
    im=Image.new('RGB',(960,96),(24,24,28)); d=ImageDraw.Draw(im); d.ellipse((30,28,70,68),fill=(255,190,60) if on else (70,70,76)); d.text((100,24),s,font=F,fill=(240,240,240)); return np.asarray(im)
dur=[]
ev=[l.split() for l in open('demo.txt') if ' shh ' in l]; dn=[(float(a[0])/1000,int(a[3-1]) if 0 else int(a[2])) for a in ev]
cache={}
t=np.array([float(l.split()[0]) for l in open('demo.times')])/1000; a=np.memmap('demo.frames','>u2','r').reshape(-1,240,240); T0=1.15; T=J['end']-.1
p=subprocess.Popen(['ffmpeg','-y','-loglevel','error','-f','rawvideo','-pix_fmt','rgb24','-s','960x1056','-r','30','-i','-','-ss',str(T0),'-f','s16le','-ar','48000','-ac','1','-i','demo.audio','-c:v','libx264','-crf','20','-preset','veryfast','-pix_fmt','yuv420p','-c:a','aac','-b:a','160k','-shortest','-movflags','+faststart',sys.argv[1]],stdin=subprocess.PIPE)
last=-1
for n in range(int((T-T0)*30)):
    x=T0+n/30; k=max(0,np.searchsorted(t,x,'right')-1)
    if k!=last:
        f=a[k]; big=np.stack([(f>>11)*255//31,(f>>5&63)*255//63,(f&31)*255//31],-1).astype('uint8').repeat(4,0).repeat(4,1); last=k
    c=max(0,np.searchsorted(ct,x,'right')-1); on=0
    for q,v in dn:
        if q<=x: on=v
    key=(caps[c][1],on)
    if key not in cache: cache[key]=strip(*key)
    p.stdin.write(big.tobytes()); p.stdin.write(cache[key].tobytes())
p.stdin.close(); p.wait()
