from s1 import *
LAB={}
for l in open('src/Suikoden1/suikoden1_rooms.txt',encoding='utf-8'):
    if '=' in l and l[0]!='#': a,b=l.split('=',1); LAB[a.strip()]=b.strip()
files=set(V)
def dest(v,a):
    m,x,y=a; n=len(V[v]['eventData'])
    if m<250: return f'{v}.{m}' if m<n else None
    if m==252:
        f=LAB.get(f'v{v[1]}@{x}') or f'v{v[1]}{x+1:x}'
        return f'{f}.{y}' if f in files and y<len(V[f]['eventData']) else (f'{f}.0' if f in files else None)
    return 'world'
G=collections.defaultdict(set)
for e in E:
    if not e['zone'] and not(e['tap'] and e['ok']): continue   # scenes that carry the player off are no roads
    for o,a in e['c']:
        if o==3:
            d=dest(e['v'],a)
            if d: G[f"{e['v']}.{e['m']}"].add(d)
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
