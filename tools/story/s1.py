import pickle,sys,collections
S=sys.argv[1]
V=pickle.load(open(S+'/VIL.pkl','rb')); W={**pickle.load(open(S+'/W.pkl','rb')),0x43:2}
def walk(b):
    i=0;o=[]
    while i<len(b):
        op=b[i]
        if op==0xfd: return o,True
        if op in(0x15,0x2f): j=i+2+max(0,(b[i+1]&0x7f)-1)
        elif op==0x32:
            j=i+2
            while j<len(b) and b[j]!=5:j+=2
            j+=1
        elif op in W: j=i+1+W[op]
        else: return o,False
        o.append((op,tuple(b[i+1:j]))); i=j
    return o,False
FW={0:0,1:2,2:2,3:0,4:1,5:0,7:2,8:2,9:2,10:2,11:2,12:2,13:1,14:1,15:1,16:1,17:1,18:2,19:2,20:2,21:1,22:2,23:1,24:2,25:1,26:0}
def form(f):
    i=0;r=[]
    while i<len(f) and f[i]!=6:
        w=FW.get(f[i],1)
        r.append((f[i],tuple(f[i+1:i+1+w]))); i+=1+w
    return r
E=[]
for v,x in V.items():
  for m,e in enumerate(x['eventData']):
    for i,w in enumerate(e['eventDat']):
      E.append(dict(v=v,m=m,i=i,x=w['x'],y=w['y'],put=w['putno'],img=w['image'],raw=bytes(w['eventCom']),flag=w['flag1'],f=form(bytes(w['eventForm'])),c=walk(bytes(w['eventCom']))[0],ok=walk(bytes(w['eventCom']))[1]))
NEED={a for e in E for o,a in e['f'] if o==7}; USED=set(); PAR={a for e in E for o,a in e['c'] if o==9}
for e in E: USED|={a for o,a in e['f'] if o in(7,8)}
for e in E:
    e['on']={a for o,a in e['f'] if o==7}; e['off']={a for o,a in e['f'] if o==8}
    e['sets']={a for o,a in e['c'] if o==9 and a[1]&(a[1]-1)==0}
    if not e['ok'] or not e['sets'] or e['off']-e['sets']: e['sets']|={(e['raw'][k+1],e['raw'][k+2]) for k in range(len(e['raw'])-2) if e['raw'][k]==9 and (e['raw'][k+1],e['raw'][k+2]) in (USED-PAR)|e['off']}
    e['clr']={a for o,a in e['c'] if o==0x29}
    e['own']=e['sets']&e['off'] or (e['sets']&NEED)-e['on']
    e['off']=e['off']|e['own']
    d=dict(e['f']); x=d.get(11) or d.get(1); y=d.get(12) or d.get(2); e['zone']=(*(x or (0,255)),*(y or (0,255))) if x or y else None
    e['push']=4 in d; e['tap']=5 in d
E_=E
