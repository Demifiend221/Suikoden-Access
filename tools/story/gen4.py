import sim2; from sim2 import *
CALLED={'vb07':'Ryube Forest','vb09':'the house in the forest','vb12':'the shrine','vb14':'Mercenary Fortress','vc14':'Sindar Ruins','ve03':'Greenhill Forest','ve07':'New Leaf Academy','ve14':'Greenhill Forest','ve15':'Greenhill Forest',
 'vf06':'Banner Pass','vf07':'Banner Pass','vh04':'Two River Sewers','vh10':'Kobold Village Forest','vi02':'Rockaxe Town','vi04':'Rockaxe Castle','vi05':'Rockaxe Castle','vi06':'Rockaxe Town','vi07':'Rockaxe Castle','vi09':'Rockaxe Castle','vi10':'Rockaxe Castle'}
_nm=sim2.nm
def nm(v):
    x=_nm(v); return x if x not in('','None') else CALLED.get(v,x)
assert all(_nm(v) in('','None') for v in CALLED)
KIND.update({34:'shop',35:'rune shop',36:'scroll maker',37:'blacksmith'})
SVC=collections.defaultdict(dict)
for v,mi,t,fo,c in EV:
    for k in [a[0] for o,a in f(fo) if o==5]:
        for o,a in walk2(c)[0]:
            if o==96 and a[0] in KIND and ob(v,mi,k):
                q=KIND[a[0]]
                if q=='shop': q='armor shop' if a[7]==1 else 'item shop'
                SVC[v,mi].setdefault((q,ob(v,mi,k)['x'],ob(v,mi,k)['y']),1)
towns={nm(k[0]) for k,s in SVC.items() if s and nm(k[0])}-{'Trial Road','Muse-Highland Checkpoint'}
R={v:regs(v) for v in M if v[0]=='v'}
def dest(v,mi,x,y,de,pre):
    if de[0] is None: return (v,)+de[1:]
    if de[0]=='?':
        c=min(pre[mi],key=lambda p:abs(sum(p[0])-sum(x))+abs(sum(p[1])-sum(y)),default=None)
        if not c: return None
        de=(c[2],)+de[1:]
    return ('world',)+de[1:] if de[0][0]>=11 else ((fname(*de[0]),)+de[1:] if fname(*de[0]) in M else None)
arr=set(); out=set(); dis=C(); D={}
for v,(r,pre) in R.items():
    alt=collections.defaultdict(set)
    for mi,x,y,dr,de in r:
        q=dest(v,mi,x,y,de,pre)
        if not q: continue
        if q[0]=='world' or (nm(q[0]) and nm(v) and nm(q[0])!=nm(v)): out.add((v,mi))
        elif q[1]<n(q[0]) if False else True: pass
        if q[0]!='world' and q[1]<len(M[q[0]]['eventdata']['mapeventdat']): arr.add(q); D[v,mi,x,y,dr]=q
        alt[mi,x,y].add((q[0]=='world',nm(q[0]) if q[0]!='world' else '',q[1:] if q[0]==v else 0))
    for k,s in alt.items(): dis[len(s)]+=1
out-={('vh05',1),('ve07',0),('ve07',1),('vi06',1),('vi06',2)}   # indoors, next to an area with its own name
lines={}
for (v,mi),s in SVC.items():
    here=[q for q in arr if q[0]==v and q[1]==mi]
    for kind,sx,sy in s:
        if (sx,sy)==(0,0) or not here: continue
        d=lambda q:max(abs(sx-q[2]),abs(sy-q[3])); m=min(map(d,here))
        for q in sorted(here):
            if (d(q)<=30 and d(q)<=m+4) or len(here)==1: lines.setdefault(q,set()).add(kind)
for q in arr:
    if q[0]=='vk02' and q[1]==7: lines.setdefault(q,set()).add('blacksmith')   # his keeper has no place of his own there
ROOM={}
def room(f,**k):
    for m,x in k.items(): ROOM[f,int(m[1:])]=x
room('vk02',_0='bath',_1='armor shop',_3='rune shop',_5='appraiser',_7='blacksmith',_9='scroll maker',_11='trading post',**{f'_{i}':'empty room' for i in(2,4,6,8,10,12)})
room('vk03',_0='dojo'); room('vk04',_0='gambling hall',_1='barracks',_2='barracks, side room',_4='barracks, side room')
room('vk06',_0='hall by the bath',_1='hall by the laundry terrace',_2='restaurant',_3='restaurant')
room('vk07',_3='hall outside the great hall',_4='hall below the great hall',_5='passage to the living quarters',_6='passage to the theater',_7='passage to the barracks')
for f in('vk08','vk31'): room(f,_0='hall by the tavern',_1='tavern',_2='inn and item shop')
room('vk09',_0='theater',_1='theater stage',_2='theater'); room('vk11',_0='garden',_1='thicket path',_2='garden',_3='garden',_4='garden')
room('vk12',_0='library',_1='library, books and maps'); room('vk13',_0='living quarters',_1='living quarters',_2='living quarters',_3='hall by your room',_4='hall by your room',_5='living quarters',_6='living quarters',_7='living quarters',_8='stairs to the roof')
room('vk14',_0='terrace garden',_1='terrace garden'); room('vk15',_0='roof'); room('vk16',_0='your room')
room('vk17',_0='lower level',_1='stairs to the dungeon',_2='dungeon cells',_3='stairs to the docks',_4='docks, indoors'); room('vk18',_0='laundry terrace',_1='laundry terrace')
room('vk19',_0='farm'); room('vk20',_0='restaurant terrace',_1='restaurant terrace'); room('vk21',_0='tower',_1='tower top'); room('vk22',_0='docks'); room('vk23',_0='graveyard')
room('vk24',_0='great hall'); room('vk26',_0='great hall')
for f in('vk29','vk32'): room(f,_0='entrance hall',_1='passage to the bath and restaurant',_2='passage to the barracks',_4='hall below the great hall')
HOUSE='vb03.1:52,87 vb03.1:128,203 vb03.1:184,145 vb05.1:36,141 vb05.1:110,39 vb05.1:128,139 vb18.1:36,141 vb18.1:110,39 vb18.1:128,139 vd01.1:50,123 vd01.1:68,110 vd01.1:86,122 vd01.1:128,120 vh02.1:48,59 vh02.1:98,109 vh02.1:178,101 vg13.1:105,201 vi12.1:38,92'.split()
for h in HOUSE+['vb05.1:54,43','vb18.1:50,91','vc06.1:160,116']:
    q=(h[:4],int(h[5]))+tuple(map(int,h[7:].split(',')))
    assert q in arr,q
    lines.setdefault(q,{'house'} if h in HOUSE else {{'vb05':'inn','vb18':'armor shop','vc06':'fortune teller'}[h[:4]]})
# dead ends: one doorway out, one arrival in, both to the same neighbour in the same file, nobody to talk to
o_=collections.defaultdict(list); i_=collections.defaultdict(set)
for (v,mi,x,y,dr),q in D.items():
    if q[:2]!=(v,mi): o_[v,mi].append((x,y,q)); i_[q[:2]].add((v,mi)+q[2:])
nreg=C((v,k[0]) for v,(r,_) in R.items() for k in {(z[0],z[1],z[2]) for z in r})
talky={(v,mi) for v,mi,t,fo,c in EV if any(q in(23,24) for q,a in walk2(c)[0]) and not any(q==101 and tuple(a[:2])==(4,7) for q,a in walk2(c)[0])}
DEAD=[k for k,l in o_.items() if len({q for _,_,q in l})==1 and len({(x,y) for x,y,_ in l})==1 and nreg[k]==1 and l[0][2][0]==k[0] and len(i_[k])==1 and k not in talky
      and nm(k[0]) and nm(k[0]) not in towns and k[1]>0]
for v,m in DEAD: ROOM.setdefault((v,m),f'area {m+1}, dead end')
print('dead ends',sorted(DEAD))
# hand-written: the first areas, read off the scenes that play in each room
room('va01',_0='the camp',_1='a tent',_2='the forest path',_3='the woods')
room('vb09',_0='the clearing',_1='the house')
for f in('vb11','vb14','vb19'): room(f,_0='main hall',_1='upper floor',_2='basement')
for x,t in((19,'your tent'),(59,"the soldiers' tent"),(99,"the captain's tent")): lines[('va01',1,x,29)]={t}
# Which way a doorway in a dungeon leads: the nearest other place beyond it, not counting the way back
W=collections.defaultdict(set)
for v,(r,pre) in R.items():
    for mi,x,y,dr,de in r:
        q=dest(v,mi,x,y,de,pre)
        if not q: continue
        if q[0]=='world': W[v,mi].add('the '+{0:'southern ',1:'northern ',2:'western ',3:'eastern '}.get(dr,'')+'world map exit')
        else:
            k=(q[0],q[1] if q[1]<len(M[q[0]]['eventdata']['mapeventdat']) else 0)
            a,b=nm(q[0]),nm(v)
            W[v,mi].add(k if a==b or not a or a=='None' else a)
CH=C((v,mi) for v,mi,t,fo,c in EV if any(o==5 for o,a in sim2.f(fo)) and any(q==101 and tuple(a[:2])==(4,7) for q,a in walk2(c)[0]))
def beyond(a,b):
    seen={a,b}; now=[b]; chests=CH[b]
    while now:
        n_={x for k in now for x in W[k] if isinstance(x,str)}
        if n_:
            t=sorted(n_)[:2]
            if len(t)==2 and all(z.endswith(' world map exit') for z in t): t=[t[0][:-len(' world map exit')],t[1][4:]]
            return 'toward '+' or '.join(t)
        now=[x for x in {y for k in now for y in W[k] if not isinstance(y,str)} if x not in seen]
        seen.update(now); chests+=sum(CH[k] for k in now)
    return 'dead end'+(f' with {chests} treasure chests' if chests>1 else ' with a treasure chest' if chests else '')
way=collections.defaultdict(set)
for (v,mi,x,y,dr),q in D.items():
    if q[0]!=v or q[1]==mi or nm(v) in towns or v in('va01','vb09','vb11','vb14','vb19') or q in lines: continue
    name=ROOM.get((v,q[1]),f'area {q[1]+1}')
    if 'dead end' in name: name=f'area {q[1]+1}'
    way[q].add(f'{name}, {beyond((v,mi),(v,q[1]))}')
WAY={q:next(iter(t)) for q,t in way.items() if len(t)==1 and not next(iter(t)).startswith('None')}
print('ways',len(WAY),'unclear',len(way)-len(WAY))
order=["your tent","the soldiers' tent","the captain's tent",'house','fortune teller','inn','item shop','armor shop','blacksmith','rune shop','appraiser','trading post','scroll maker']
o=['# Suikoden II room labels, in our own words. No game text.','# Written by the mod\'s authors\' tools from where shopkeepers stand; safe to correct by hand.',
   '# <area file>.<map>:<x>,<y> = what the doorway arriving there leads to','# <area file>.<map> = outside    a street or square, not a room; anything else is the name of the room','# <area file> name = the number the game keeps the area name under','# <area file> called = our name for an area the game leaves unnamed','# <area file> = town      its rooms are houses and shops, not dungeon areas','']+[f'{v} = town' for v in sorted(M) if v[0]=='v' and nm(v) in towns]
o+=[f"{v} name = {M[v]['msdat']['name']}" for v in sorted(M) if v[0]=='v' and _nm(v) not in ('','None')]
o+=[f'{v} called = {x}' for v,x in sorted(CALLED.items())]
o+=[f'{v}.{m} = outside' for v,m in sorted(out) if nm(v) in towns and (v,m) not in ROOM]
o+=[f'{v}.{m} = {x}' for (v,m),x in sorted(ROOM.items())]
o+=[f'{q[0]}.{q[1]}:{q[2]},{q[3]} = '+' and '.join(k for k in order if k in ks) for q,ks in sorted(lines.items())]
o+=[f'{q[0]}.{q[1]}:{q[2]},{q[3]} = {t}' for q,t in sorted(WAY.items())]
open('src/Suikoden2/suikoden2_rooms.txt','w',encoding='utf-8',newline='\n').write('\n'.join(o)+'\n')
print('alternatives per doorway',dis,'service arrivals',len(lines),'outdoor maps',sum(' = outside' in z for z in o)-1)
t=C(); ex=collections.defaultdict(set)
for (v,mi,x,y,dr),q in D.items():
    if q in lines: s='service'
    elif nm(q[0])!=nm(v): s='town' if nm(q[0]) else 'unnamed'
    elif nm(v) in towns: s='outside' if (q[0],q[1]) in out else 'building' if (v,mi) in out else 'room'
    else: s='area n'
    t[s]+=1; ex[s].add(nm(v)+f' {v}.{mi}')
print(t); print({k:sorted(s)[:7] for k,s in ex.items()}); print('towns',sorted(towns))
print('W',{k:W2[k] for k in sorted(W2) if k<255}); print('F',F)

