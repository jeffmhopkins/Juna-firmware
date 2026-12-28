# Scenario for voicebench: every voice and every blend of two, with chords, vowels or dialects, and each way to play her.
# python3 voices.py <babble 0..3>
import random,sys
b=int(sys.argv[1]); random.seed(5+b)
for v in range(32):
    for chord in (0,.3,.97):
        vowel=random.choice([0,.25,.5,.667,.833,1] if b else [.2,.62,.68,.72,.80,.86,1])
        for jacks,gate,glen,clk in ((32,6000,3500,0),(48,6000,3500,6000),(0,0,0,0),(16,0,0,6000)):
            print(30,chord,round(.35+.4*random.random(),3),round(v/31,4),vowel,0,jacks,gate,glen,clk,b)
