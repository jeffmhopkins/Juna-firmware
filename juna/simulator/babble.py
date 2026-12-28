# The Babble demo: like demo.py it writes demo.txt and demo.json, for run and vid2.py. python3 babble.py
import json
L=[]; caps=[]; t=2500
def ev(t,s): L.append((int(t),f"{int(t)} {s}"))
for a in ["perf 1 0","knob 2 0.22","knob 1 0.56","knob 3 0","knob 0 0"]: ev(0,a)      # nothing patched
def press(d,cap,after):
    global t
    caps.append((t,cap)); ev(t,"shh 1 0"); t+=d; ev(t,"shh 0 0"); t+=after
caps.append((0,"Babble off"))
ev(1800,"knob 3 0.5")
press(2150,"Hold SHH 2 seconds: menu opens",700)
press(110,"Tap SHH: next",600); press(800,"Hold SHH: pick Babble",900)
press(110,"Tap SHH: A lot",900); press(800,"Hold SHH: done",500)
for _ in range(8): press(110,"Tap SHH: next",260)
press(800,"Hold SHH: pick Exit",300)
D=[("Storyteller",.5),("Lullaby",0),("Bright",.25),("Rolling",.667),("Hushed",.833),("Bouncy",1)]
for n,k in D: caps.append((t,f"Nothing patched, VOWEL at {n}")); ev(t,f"knob 3 {k}"); t+=4500
ev(t,"jack 5 1"); E=310
mel=[(57,1),(60,1),(62,1),(64,1),(62,2),(60,1),(57,1),(55,1),(57,1),(60,1),(62,1),(57,3)]
for n,k in D[:1]+D[5:]:
    caps.append((t,f"GATE patched, {n}")); ev(t,f"knob 3 {k}")
    for m,d in mel: ev(t,f"knob 1 {round((m-24)/60,4)}"); ev(t+8,"gate 1 0"); t+=d*E; ev(t-45,"gate 0 0")
    t+=600
ev(t,"jack 5 0"); ev(t,"jack 4 1"); caps.append((t,"CLOCK patched, with a chord")); ev(t,"knob 0 0.97"); ev(t,"knob 3 0.5")
for i in range(16): ev(t+20,"clk 1 0"); ev(t+60,"clk 0 0"); t+=320
t+=600
L.sort(key=lambda x:x[0]); open('demo.txt','w').write('\n'.join(x[1] for x in L)+'\n')
json.dump(dict(caps=caps,end=t/1000),open('demo.json','w')); print(t/1000)
