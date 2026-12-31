import sys; S=sys.argv[1]; sys.path.insert(0,S)
from order import *
OPT={(0,8),(0,16),(0,64),(1,2),(1,4),(1,8),(1,32),(2,2),(2,4)}   # Garrison: optional visits and the guards who turn you back
ZONES_ONLY=lambda p:p['talk'] is None
fb=lambda s:' '.join(f'{a}.{b}' for a,b in sorted(s))
rows={}; ONCE={}
for p in P:
    v=p['v']; main=[b for b in p['own']]
    on=[b for b in p['on'] if b[0] not in SCR]; own=[b for b in main if b[0] not in SCR]
    if v=='va01':
        if set(main)<=OPT: continue
        if (0,1) in main and p['talk']: continue
    elif v=='va09':
        if (0,128) in p['on'] and (2,8) in main: continue   # the same scene reached early; the captain comes first
    elif not own: continue                      # only the area's own bookkeeping
    elif not on and not (ZONES_ONLY(p) or v in('vc12','vc13')): continue   # someone to meet, not the story
    n=max(N[b] for b in main); d=max(D[b] for b in main)
    if v in('va01','va09'): d=max(b[0]*8+b[1].bit_length() for b in main)-40   # the opening uses flags other areas use again
    # a visit nothing ever follows from, opened long ago: people to recruit and sights
    where=f"talk {p['talk'][0]}" if p['talk'] else 'zone %d %d %d %d %d'%((p['z'][0] or (0,999))+(p['z'][1] or (0,999))+((p['face'][0] if p['face'] else -1),)) if (p['z'][0] or p['z'][1]) else 'auto'
    k=(f"{v}.{p['mi']}",where,fb(p['on']),fb(p['off']))
    if k in rows: rows[k]=(min(d,rows[k][0]),max(n,rows[k][1]),rows[k][2]|set(main))
    else: rows[k]=(d,n,set(main)); ONCE[k]=p['once']
G=collections.defaultdict(set)
# area 12 is the world map, its number the region: files wa to wk. Others from 11 on are pictures and films.
world=lambda a: f'w{chr(97+a[1])}.0' if a[0]==12 and a[1]<=10 else 'world'
for v in M:
    if v=='wf': continue
    r,pre=regs(v)
    for mi,x,y,dr,de in r:
        if de[0] is None: q=f'{v}.{de[1]}'
        elif de[0]=='?':
            c=min(pre[mi],key=lambda p:abs(sum(p[0])-sum(x))+abs(sum(p[1])-sum(y)),default=None)
            if not c: continue
            q=world(c[2]) if c[2][0]>=11 else f"{fname(*c[2])}.{de[1]}"
        elif de[0][0]>=11: q=world(de[0])
        else: q=f"{fname(*de[0])}.{de[1]}"
        if q!='world' and (q.split('.')[0] not in M): continue
        if q!='world':
            cnt=len(M[q.split('.')[0]]['eventdata']['mapeventdat']); m2=int(q.split('.')[1])
            if m2>=cnt:
                if q.split('.')[0]==v: continue
                q=q.split('.')[0]+'.0'
        G[f'{v}.{mi}'].add(q)
o=['# Suikoden II story steps, numbers only, no game text. Generated from the area scripts.',
   '# step <file.map>; <where>; <story flags needed>; <flags that must be clear>; <flags it sets>; <depth>; <steps that follow>; <bits of ewflg that must be clear: asked already since coming in>',
   '# hint <flag> = what to do, in our own words',
   '# way <file.map> = rooms its exits lead to']
for (m,w,on,off),(d,n,s) in sorted(rows.items()): o.append(f'step {m}; {w}; {on}; {off}; {fb(s)}; {d}; {n}; {ONCE[(m,w,on,off)]}')
HINT={'0.4':'step outside your tent','0.32':'go to sleep in your tent','1.16':'follow the path east through the woods','2.1':'go back into the camp and report to the captain',
 '2.8':'the cliff at the Waterfall','2.16':'the edge of the cliff','2.32':'the edge of the cliff','4.1':'go into the town','5.2':'the way out of town',
 '166.2':'the fortress courtyard','166.4':'go into Toto Village','166.8':"Pilika's house",
 '161.4':'put away the rope','161.8':'tell Pohl you are done'}
o+=[f'hint {k} = {x}' for k,x in HINT.items()]
o+=[f'way {k} = '+' '.join(sorted(q)) for k,q in sorted(G.items())]
open('src/Suikoden2/suikoden2_story.txt','w',encoding='utf-8',newline='\n').write('\n'.join(o)+'\n')
print(len(rows),'steps',len(G),'rooms'); print([l for l in o if l.startswith('step va01') or l.startswith('step va09') or l.startswith('step va03') or l.startswith('way va01')])
