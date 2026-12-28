E=230; L=[]; caps=[]
def ev(t,s): L.append((int(t),f"{int(t)} {s}"))
for a in ["perf 1 0","jack 5 1","knob 2 0.03","knob 1 0.6","knob 3 0","knob 0 0"]: ev(0,a)
A=[(72,3),(70,1),(69,2),(67,2),(65,2),(67,2),(69,2),(65,2)]; F=[(67,1),(69,1),(70,1),(67,1),(69,3),(67,1),(65,2),(64,2),(65,4)]
va=[.0,.12,.3,.45,.58]
def play(t,ns,o,vow,ch):
    ev(t-60,f"knob 0 {ch}")
    for n,(m,d) in enumerate(ns):
        ev(t-8,f"knob 1 {round((m+o-24)/60,4)}"); ev(t-8,f"knob 3 {vow(n)}"); ev(t,"gate 1 0"); ev(t+d*E*.8,"gate 0 0"); t+=d*E
    return t
caps.append((0,"Playing"))
t=play(2500,A,0,lambda n:va[n%5],0); t=play(t,F,0,lambda n:0,.97); t+=300
ev(t,"jack 5 0"); ev(t,"knob 1 0.55"); ev(t,"knob 0 0.97"); t+=500   # a drone while the menu is used
def press(d,cap,after):
    global t
    caps.append((t,cap)); ev(t,"shh 1 0"); t+=d; ev(t,"shh 0 0"); t+=after
def tap(after=450,c="Tap SHH: next"): press(110,c,after)
press(2150,"Hold SHH 2 seconds: menu opens",900)
tap(); tap(); press(800,"Hold SHH: pick Vibrato",700); tap(1100,"Tap SHH: change it"); tap(1100,"Tap SHH: change it"); press(800,"Hold SHH: done",600)
tap(); press(800,"Hold SHH: pick Vibrato speed",700)
for _ in range(5): tap(700,"Tap SHH: change it")
press(800,"Hold SHH: done",600)
for _ in range(3): tap()
for _ in range(3): tap()
press(800,"Hold SHH: pick Exit",1600)
press(2150,"Hold SHH 2 seconds: menu opens",700); press(800,"Hold SHH: pick Screen",700)
for _ in range(4): tap()
press(800,"Hold SHH: pick Scope",2500)
press(2150,"Hold SHH 2 seconds: menu opens",600); press(800,"Hold SHH: pick Screen",500); tap(); tap(); press(800,"Hold SHH: pick String lights",2500)
press(110,"Tap SHH outside the menu: mute",2000); press(110,"Tap SHH: sing again",1500)
L.sort(key=lambda x:x[0]); open('demo.txt','w').write('\n'.join(x[1] for x in L)+'\n')
import json; json.dump(dict(caps=caps,end=t/1000),open('demo.json','w')); print(t/1000)
