from s1 import *
LAB={}
for l in open('src/Suikoden1/suikoden1_rooms.txt',encoding='utf-8'):
    if '=' in l and l[0]!='#': a,b=l.split('=',1); LAB[a.strip()]=b.strip()
files=set(V)
# Read from the game (G1_fdata_c.area_info): the places of each region, in order, and those that can be entered.
PLACES={0: ['va1.0', 'va2.0', 'va3.0', 'va4.0', 'va5.0', 'va6.1', 'va7.0', 'va8.0', 'va8.9', 'vaa.0', 'va4b.0', 'vaad.0'], 1: ['vb1.0', 'vb2.0', 'vb3.0', 'vb4.0', 'vb5.0', 'vb6.0', 'vb7.0', 'va6.2', '', '', '', '', '', '', '', '', 'vb5cg.0', 'vb5c1.0', 'vb5c2.0', 'vb5c3.0', 'vb5c4.0', 'vb5ca.0', 'vb5cb.0', 'vb5cc.0', 'vb5bg.0', 'vb5b1.0', 'vb5b2.0', 'vb5b3.0', 'vb5b4.0', 'vb5ba.0', 'vb5bb.0', '', 'vb5ag.0', 'vb5a1.0', 'vb5a2.0', '', '', '', 'vb5ab.0', '', 'vb7a.0', 'vb7d.0', 'vb8.0', 'vb9.0', 'vb5i0.0', 'vb5i2.0', 'vb5i3.0', 'vb5i4.0', 'vb5g.0'], 2: ['vc1.0', 'vc2.0', 'vc3.0', 'vc4.0', 'vc5.0', 'vc6.0', 'vb6.6', 'vc1.10', ''], 3: ['vd1.0', 'vd2.0', 'vd3.0', 'vd5.0', 'vd6.0', 'vd7.0', 'vb4.0', 've4.0', 'vf1.0'], 4: ['ve1.0', 've2.0', 've3.0', 've4.0', 've5.0', 've6.0'], 5: ['vf1.10', 'vf2.0', 'vf3.0', 'va9.0', 'vf4.0'], 6: ['vg1.0', 'vg2.0', 'vg3.0', 'vg2.0'], 7: ['vh1.0', 'vd7.0', 'vh2.0'], 8: ['vi1.0', 'vi2.0'], 9: ['vs2.0', 'vb2.0', 'vg1.0', 'vb8.0', 'vb5.0', 'vd2.0', 'vb7.0', '', '', '', '', '', '', '', '', '', 'vb5cg.0', 'vb5c1.0', 'vb5c2.0', 'vb5c3.0', 'vb5c4.0', 'vb5ca.0', 'vb5cb.0', 'vb5cc.0', 'vb5bg.0', 'vb5b1.0', 'vb5b2.0', 'vb5b3.0', 'vb5b4.0', 'vb5ba.0', 'vb5bb.0', '', 'vb5ag.0', 'vb5a1.0', 'vb5a2.0', '', '', '', 'vb5ab.0', '', 'vb7a.0', 'vb7d.0', 'vb8.0', 'vb9.0', 'vb5i0.0', 'vb5i2.0', 'vb5i3.0', 'vb5i4.0', 'vb5g.0', 'vs1.0'], 10: ['vd4.0', 'vd4.0', 'vd3.0'], 11: ['vac.0', 'vz2.0', 'vz3.0', 'vz5.0', 'va6.1', 'va7.0', 'va8.0', 'va8.9', 'vad.0', 'vz7.0', 'vz8.0', 'vz1.0', 'vzv.0']}
ENTER={0: ['va1.0', 'va2.0', 'va3.0', 'va4.0', 'va5.0', 'va6.1', 'va7.0', 'va8.0', 'va8.9', 'vaad.0'], 1: ['va6.2', 'vb1.0', 'vb2.0', 'vb3.0', 'vb4.0', 'vb5.0', 'vb5ag.0', 'vb5bg.0', 'vb5cg.0', 'vb5i0.0', 'vb5i2.0', 'vb5i3.0', 'vb5i4.0', 'vb6.0', 'vb7d.0', 'vb8.0'], 2: ['vb6.6', 'vc1.0', 'vc1.10', 'vc2.0', 'vc3.0', 'vc4.0', 'vc5.0', 'vc6.0'], 3: ['vb4.0', 'vd1.0', 'vd2.0', 'vd3.0', 'vd5.0', 'vd6.0', 'vd7.0', 've4.0', 'vf1.0'], 4: ['ve1.0', 've2.0', 've4.0', 've6.0'], 5: ['vf1.10', 'vf2.0', 'vf3.0'], 6: ['vg1.0', 'vg2.0', 'vg3.0'], 7: ['vd7.0', 'vh1.0'], 8: [], 9: ['vb2.0', 'vb5.0', 'vb5ag.0', 'vb5bg.0', 'vb5cg.0', 'vb5i0.0', 'vb5i2.0', 'vb5i3.0', 'vb5i4.0', 'vb7d.0', 'vb8.0', 'vd2.0', 'vg1.0', 'vs2.0'], 10: ['vd3.0', 'vd4.0'], 11: ['va6.1', 'va7.0', 'va8.0', 'va8.9', 'vac.0', 'vz2.0', 'vz3.0', 'vz5.0']}
REGION=lambda n: 'w'+('z' if n==11 else chr(97+n))+'.0'
def world(v,a):
    m,x,y=a
    if m==250: return PLACES[x][y] or None
    if m==251: return REGION(x)
    return 'wz.0' if v in('vac','vad') else 'wj.0' if v=='vs2' else 'w'+v[1]+'.0'
def dest(v,a):
    m,x,y=a; n=len(V[v]['eventData'])
    if m<250: return f'{v}.{m}' if m<n else None
    if m==252:
        f=LAB.get(f'v{v[1]}@{x}') or f'v{v[1]}{x+1:x}'
        return f'{f}.{y}' if f in files and y<len(V[f]['eventData']) else (f'{f}.0' if f in files else None)
    return world(v,a) if m in(250,251,254,255) else None
G=collections.defaultdict(set)
for e in E:
    if not e['zone'] and not(e['tap'] and e['ok']): continue   # scenes that carry the player off are no roads
    for o,a in e['c']:
        if o==3:
            d=dest(e['v'],a)
            if d: G[f"{e['v']}.{e['m']}"].add(d)
for n,q in ENTER.items():
    if q: G[REGION(n)]|=set(q)
EX={2:0}
ST=[]
for e in E:
    if not e['own'] or e['flag']&0x20: continue
    where=('zone',)+e['zone'] if e['zone'] else ('at',e['x'],e['y']) if e['tap'] and e['img'] in(0,255) else ('talk',e['img']) if e['tap'] else ('auto',)
    ST.append(dict(e,room=f"{e['v']}.{e['m']}",where=where,extra=sorted({o for o,a in e['f'] if o in(14,15,16,17,18,19,20,21,22,23,24,25,26)})))
for s in ST:
    if (s['v'],s['m'],s['i'])==('vb5cg',0,16): s['own']=s['sets']=set()
ST=[s for s in ST if s['own']]
setter=collections.defaultdict(list); need=collections.Counter()
for s in ST:
    for f in s['own']: setter[f].append(s)
for e in E:
    for f in e['on']: need[f]+=1
anyset=collections.defaultdict(list)
for e in E:
    for f in e['sets']: anyset[f].append(e)
