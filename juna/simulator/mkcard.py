# a small FAT32 card with stand-in face clips (flat colours with a moving bar), so the face player has something to play
import struct,numpy as np
SPC=64; nres=32; nfat=1; fatsz=1024; tot=1024*1024
def clip(n,col,snd=False):
    o=b''
    for i in range(n):
        f=np.full((240,240),col,'>u2'); f[:, (i*8)%232:(i*8)%232+8]=0xFFFF; o+=f.tobytes()
        if snd: o+=(np.sin(np.arange(1600)*.05)*8000).astype('<i2').tobytes()+bytes(384)
    return o
files={'IDLE    BIN':clip(60,0xF81F),'BOOT    BIN':clip(30,0x07E0,False),'GLANCE  BIN':clip(30,0x001F)}
part=2048; img=bytearray(512*(part+nres+fatsz*nfat))
img[446:462]=struct.pack('<B3sB3sII',0,b'\0\0\0',0x0C,b'\0\0\0',part,tot); img[510:512]=b'\x55\xaa'
b=bytearray(512); b[0:3]=b'\xEB\x58\x90'; b[3:11]=b'MSDOS5.0'; struct.pack_into('<HBHBHHBHHHII',b,11,512,SPC,nres,nfat,0,0,0xF8,0,63,255,part,tot)
struct.pack_into('<IHHIHH',b,36,fatsz,0,0,2,1,6); b[82:90]=b'FAT32   '; b[510:512]=b'\x55\xaa'
img[part*512:part*512+512]=b
fat=[0x0FFFFFF8,0x0FFFFFFF,0x0FFFFFFF]; root=b''; data=b''; cl=3
for n,d in files.items():
    k=-(-len(d)//(SPC*512)); fat+=[cl+i+1 for i in range(k-1)]+[0x0FFFFFFF]
    root+=struct.pack('<11sBBBHHHHHHHI',n.encode(),0x20,0,0,0,0,0,cl>>16,0,0,cl&0xFFFF,len(d)); data+=d+bytes(k*SPC*512-len(d)); cl+=k
o=(part+nres)*512; img[o:o+4*len(fat)]=struct.pack('<%dI'%len(fat),*fat)
open('card.img','wb').write(bytes(img)+root+bytes(SPC*512-len(root))+data)
