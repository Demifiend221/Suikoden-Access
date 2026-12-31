import sys; sys.path.insert(0,sys.argv[1]); from g1a import *
fb=lambda s:' '.join(f'{a}.{b}' for a,b in sorted(s))
# a flag some scene both waits for and sets is only believed where it is waited for
RAWOFF={a for e in E for o,a in e['f'] if o==8}
rows={}
SIDE=lambda b: b[0]>=36 or b[0] in(19,20,21,22,23,34,35) or b in((24,32),(24,64),(18,1))
PL={f:(f[0]*8+f[1].bit_length()-1)*10 for f in USED if f[1] and not SIDE(f)}
# the Village of the Elves comes between 16.1 and 16.2, whatever its numbers say
PL.update({(17,32):1281,(17,64):1282,(18,1):1283,(18,2):1284,(18,4):1285,(34,4):2715})
for _ in range(12):
    for s in ST:
        for f in s['own']:
            if f in PL or not s['on'] or not all(o in PL for o in s['on']): continue
            PL[f]=max(PL[o] for o in s['on'])+1
for s in ST:
    realoff={a for o,a in s['f'] if o==8}
    own={f for f in s['own'] if f[1]}
    ok={f for f in own if f in realoff or f not in RAWOFF or not any(f in {a for o,a in t['f'] if o==8} for t in setter[f])}
    if not ok: continue
    w=s['where']
    if w[0]=='zone' and w[1]>=250: continue
    if w[0]=='at' and (w[1] in(0,254,255)): continue
    n=sum(need[f] for f in ok)
    if not s['on'] and n==0: continue                       # a visit nothing follows from
    if not s['on'] and w[0]!='zone' and min(ok)[0]>=160 and n<2 and s['v'][:3] in('vb1','vb2','vb6','vb5'): continue  # somebody to recruit
    d=min((PL[f] for f in ok if f in PL),default=-1)
    unsure=int(any(o in(16,18,19,20,21,22,23,25) for o in s['extra']))
    k=(s['room'],' '.join(map(str,w)),fb(s['on']),fb(s['off']-s['sets']|ok))
    r=rows.setdefault(k,[d,n,set(),unsure]); r[2]|=ok; r[1]=max(r[1],n)
o=['# Suikoden I story steps, numbers only, no game text. Generated from the area scripts.',
   '# step <file.map>; <where>; <story flags needed>; <flags that must be clear>; <flags it sets>; <place in the story, negative = on the side>; <steps that follow>; <1 = also depends on the party or the castle>',
   '# hint <flag> = what to do, in our own words','# way <file.map> = rooms its exits lead to','# ride <file.map> = where a scene there carries the player']
RIDE={'va4.0':'vaa.0'}
for k,(d,n,x,u) in sorted(rows.items()): o.append(f'step {k[0]}; {k[1]}; {k[2]}; {k[3]}; {fb(x)}; {d}; {n}; {u}')
HINT={}
try: exec(open(S+'/hint1.py',encoding='utf-8').read())
except FileNotFoundError: pass
o+=[f'hint {k} = {x}' for k,x in HINT.items()]+[f'way {k} = '+' '.join(sorted(q)) for k,q in sorted(G.items())]+[f'ride {k} = {x}' for k,x in RIDE.items()]
open('src/Suikoden1/suikoden1_story.txt','w',encoding='utf-8',newline='\n').write('\n'.join(o)+'\n')
print(len(rows),'steps',len(G),'rooms')
