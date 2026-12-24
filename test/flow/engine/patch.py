# Local test tool. Gives every engine call in the Unity assemblies a managed
# body so that plugin pages can be laid out without the engine.
import struct,sys,os
U1,U2,U4='1','2','4'
T={0:'2sggg',1:('RS','s','s'),2:'4',6:None}
S={ # column kinds: digits are fixed sizes, s/g/b heaps, #n table index, letters coded index
0x00:['2','s','g','g','g'],0x01:['RS','s','s'],0x02:['4','s','s','TDR','#4','#6'],0x03:['#4'],0x04:['2','s','b'],0x05:['#6'],
0x06:['4','2','2','s','b','#8'],0x07:['#8'],0x08:['2','2','s'],0x09:['#2','TDR'],0x0A:['MRP','s','b'],0x0B:['2','HC','b'],
0x0C:['HCA','CAT','b'],0x0D:['HFM','b'],0x0E:['2','HDS','b'],0x0F:['2','4','#2'],0x10:['4','#4'],0x11:['b'],0x12:['#2','#20'],
0x13:['#20'],0x14:['2','s','TDR'],0x15:['#2','#23'],0x16:['#23'],0x17:['2','s','b'],0x18:['2','#6','HS'],0x19:['#2','MDR','MDR'],
0x1A:['s'],0x1B:['b'],0x1C:['2','MF','s','#26'],0x1D:['4','#4'],0x1E:['4','4'],0x1F:['4'],0x20:['4','2','2','2','2','4','b','s','s'],
0x21:['4'],0x22:['4','4','4'],0x23:['2','2','2','2','4','b','s','s','b'],0x24:['4','#35'],0x25:['4','4','4','#35'],0x26:['4','s','b'],
0x27:['4','4','s','s','IM'],0x28:['4','4','s','IM'],0x29:['#2','#2'],0x2A:['2','2','TMD','s'],0x2B:['MDR','b'],0x2C:['#42','TDR']}
C={'TDR':(2,[2,1,0x1B]),'HC':(2,[4,8,0x17]),'HCA':(5,[6,4,1,2,8,9,0xA,0,0xE,0x17,0x14,0x11,0x1A,0x1B,0x20,0x23,0x26,0x27,0x28,0x2A,0x2C,0x2B]),
'HFM':(1,[4,8]),'HDS':(2,[2,6,0x20]),'MRP':(3,[2,1,0x1A,6,0x1B]),'HS':(1,[0x14,0x17]),'MDR':(1,[6,0xA]),'MF':(1,[4,6]),
'IM':(2,[0x26,0x23,0x27]),'CAT':(3,[6,0xA]),'RS':(2,[0,0x1A,0x23,1]),'TMD':(1,[2,6])}
def sizes(rows,heap):
    out={}
    for t,cols in S.items():
        r=[]
        for c in cols:
            if c in '124' : r.append(int(c))
            elif c=='s': r.append(4 if heap&1 else 2)
            elif c=='g': r.append(4 if heap&2 else 2)
            elif c=='b': r.append(4 if heap&4 else 2)
            elif c[0]=='#': r.append(4 if rows[int(c[1:])]>0xFFFF else 2)
            else:
                bits,ts=C[c];r.append(4 if max(rows[x] for x in ts)>=(1<<(16-bits)) else 2)
        out[t]=r
    return out
def cint(b,p):
    x=b[p]
    if x&0x80==0:return x,p+1
    if x&0xC0==0x80:return ((x&0x3F)<<8)|b[p+1],p+2
    return ((x&0x1F)<<24)|(b[p+1]<<16)|(b[p+2]<<8)|b[p+3],p+4
def enc(n):
    if n<0x80:return bytes([n])
    if n<0x4000:return bytes([0x80|n>>8,n&255])
    return bytes([0xC0|n>>24,(n>>16)&255,(n>>8)&255,n&255])
def skip(b,p):
    e=b[p];p+=1
    if e in(0x0F,0x10,0x1D,0x45):return skip(b,p)
    if e in(0x1F,0x20):_,p=cint(b,p);return skip(b,p)
    if e in(0x11,0x12,0x13,0x1E):_,p=cint(b,p);return p
    if e==0x14:
        p=skip(b,p);_,p=cint(b,p);n,p=cint(b,p)
        for _ in range(n):_,p=cint(b,p)
        n,p=cint(b,p)
        for _ in range(n):_,p=cint(b,p)
        return p
    if e==0x15:
        p+=1;_,p=cint(b,p);n,p=cint(b,p)
        for _ in range(n):p=skip(b,p)
        return p
    if e==0x1B:
        cc=b[p];p+=1
        if cc&0x10:_,p=cint(b,p)
        n,p=cint(b,p)
        for _ in range(n+1):p=skip(b,p)
        return p
    return p
class Pe:
    def __init__(s,data):
        s.d=bytearray(data);d=s.d
        pe=struct.unpack_from('<I',d,0x3C)[0];s.coff=pe+4
        s.n=struct.unpack_from('<H',d,s.coff+2)[0];s.opt=s.coff+20
        ohs=struct.unpack_from('<H',d,s.coff+16)[0];s.plus=struct.unpack_from('<H',d,s.opt)[0]==0x20B
        s.sec=s.opt+ohs;dd=s.opt+(112 if s.plus else 96)
        s.clr=s.off(struct.unpack_from('<I',d,dd+14*8)[0])
        rva,size=struct.unpack_from('<II',d,s.clr+8);m=s.off(rva);s.mro=m
        vl=struct.unpack_from('<I',d,m+12)[0];s.ver=bytes(d[m:m+16+vl]);p=m+16+vl+2
        cnt=struct.unpack_from('<H',d,p)[0];p+=2;s.st=[]
        for _ in range(cnt):
            o,z=struct.unpack_from('<II',d,p);p+=8;e=d.index(0,p);name=d[p:e].decode();p+=((e-p)//4+1)*4
            s.st.append([name,bytes(d[m+o:m+o+z])])
        s.heap=dict(s.st)
        b=s.heap['#~'];s.head=b[:8];h=b[6];valid,s.sorted=struct.unpack_from('<QQ',b,8);p=24
        s.rows=[0]*64
        for i in range(64):
            if valid>>i&1:s.rows[i]=struct.unpack_from('<I',b,p)[0];p+=4
        z=sizes(s.rows,h);s.t={}
        for i in range(64):
            if not s.rows[i]:continue
            fmt='<'+''.join('H' if x==2 else 'I' for x in z[i]);w=struct.calcsize(fmt)
            s.t[i]=[list(x) for x in struct.iter_unpack(fmt,b[p:p+w*s.rows[i]])];p+=w*s.rows[i]
        s.blob=bytearray(s.heap['#Blob']);s.strs=bytearray(s.heap['#Strings']);s.sc={};s.bc={}
    def off(s,rva):
        for i in range(s.n):
            o=s.sec+40*i;vs,va,rs,ro=struct.unpack_from('<IIII',s.d,o+8)
            if va<=rva<va+max(vs,rs):return rva-va+ro
        raise ValueError(hex(rva))
    def str(s,o):return s.strs[o:s.strs.index(0,o)].decode('utf-8')
    def sig(s,o):n,p=cint(s.blob,o);return bytes(s.blob[p:p+n])
    def adds(s,x):
        if x not in s.sc:s.sc[x]=len(s.strs);s.strs+=x.encode()+b'\0'
        return s.sc[x]
    def addb(s,x):
        if x not in s.bc:s.bc[x]=len(s.blob);s.blob+=enc(len(x))+x
        return s.bc[x]
    def add(s,t,row):s.t.setdefault(t,[]).append(row);return len(s.t[t])
    def save(s,code_maker):
        d=s.d;va,vs,al,fa=0,0,struct.unpack_from('<I',d,s.opt+32)[0],struct.unpack_from('<I',d,s.opt+36)[0]
        o=s.sec+40*(s.n-1);vs,va,rs,ro=struct.unpack_from('<IIII',d,o+8)
        dd=s.opt+(112 if s.plus else 96);assert ro+rs>=len(d) or struct.unpack_from('<I',d,dd+32)[0]>=ro+rs
        struct.pack_into('<II',d,dd+32,0,0)
        d+=b'\0'*(ro+rs-len(d));del d[ro+rs:]
        base=va+rs
        code=code_maker(base)
        while len(code)%4:code+=b'\0'
        heap=(1 if len(s.strs)>0xFFFF else 0)|(2 if len(s.heap['#GUID'])>0xFFFF*16 else 0)|(4 if len(s.blob)>0xFFFF else 0)
        rows=[len(s.t.get(i,[])) for i in range(64)];z=sizes(rows,heap);valid=sum(1<<i for i in range(64) if rows[i])
        tb=bytearray(s.head[:6]+bytes([heap,1])+struct.pack('<QQ',valid,s.sorted))
        for i in range(64):
            if rows[i]:tb+=struct.pack('<I',rows[i])
        for i in range(64):
            if rows[i]:
                f=struct.Struct('<'+''.join('H' if x==2 else 'I' for x in z[i]))
                for r in s.t[i]:tb+=f.pack(*r)
        new={'#~':bytes(tb),'#Strings':bytes(s.strs),'#Blob':bytes(s.blob)}
        hdr=len(s.ver)+4+sum(8+(len(n)//4+1)*4 for n,_ in s.st);md=bytearray(s.ver+struct.pack('<HH',0,len(s.st)));body=bytearray();p=hdr
        for n,x in s.st:
            x=new.get(n,x);x+=b'\0'*(-len(x)%4)
            md+=struct.pack('<II',p,len(x))+n.encode()+b'\0'*(4-len(n)%4);body+=x;p+=len(x)
        md+=body;blk=bytes(code)+bytes(md);pad=(len(blk)+fa-1)//fa*fa
        d+=blk+b'\0'*(pad-len(blk))
        struct.pack_into('<IIII',d,o+8,rs+pad,va,rs+pad,ro);struct.pack_into('<I',d,o+36,0x60000020)
        struct.pack_into('<I',d,s.opt+56,(va+rs+pad+al-1)//al*al)
        struct.pack_into('<II',d,s.clr+8,base+len(code),len(md))
        return bytes(d)
def patch(path,out,impl,modid,names,publicize=True,blank=()):
    p=Pe(open(path,'rb').read());md=p.t.get(6,[]);td=p.t[2];owner=[0]*(len(md)+1)
    for i,r in enumerate(td):
        end=td[i+1][5]-1 if i+1<len(td) else len(md)
        for m in range(r[5]-1,end):owner[m]=i
    enclosing={r[0]-1:r[1]-1 for r in p.t.get(0x29,[])};value=set()
    tr=p.t.get(1,[])
    for i,r in enumerate(td):
        e=r[3]
        if e&3==1 and p.str(tr[(e>>2)-1][1]) in('ValueType','Enum'):value.add(i)
        elif e&3==0 and e and p.str(td[(e>>2)-1][1]) in('ValueType','Enum'):value.add(i)
    def full(i):
        n=p.str(td[i][1]).replace('`','_')
        if i in enclosing:return full(enclosing[i])+'_'+n
        ns=p.str(td[i][2]);return (ns.replace('.','_')+'_' if ns else '')+n
    ic=[i for i,m in enumerate(md) if m[1]&0x1000 and not m[0]]
    if publicize:
        for r in td:
            v=r[0]&7;r[0]=r[0]&~7|(2 if v>=2 else 1)
        for r in p.t.get(4,[]):
            if r[0]&7!=6:r[0]=r[0]&~7|6
        for m in md:
            if not m[2]&0x40:m[2]=m[2]&~7|6
    bodies=[]
    if ic:
        ar=p.add(0x23,[0,0,0,0,0,0,p.adds('FakeUnity'),0,0]);host=p.add(1,[(ar<<2)|2,p.adds('Host'),0]);refs={}
        miss=p.add(0xA,[(host<<3)|1,p.adds('Missing'),p.addb(b'\x00\x01\x01\x08')])
        for i in ic:
            m=md[i];sg=p.sig(m[4]);t=owner[i];cls=full(t);name=p.str(m[3]);q=1
            if sg[0]&0x10:_,q=cint(sg,q)
            cnt,q=cint(sg,q);rs=q;re=skip(sg,q);inst=bool(sg[0]&0x20);n=cnt+inst
            key='%s|%s|%d'%(cls,name,n);void=sg[rs]==1
            if key in impl:
                this=(b'\x10\x11' if t in value else b'\x12')+enc((t+1)<<2) if inst else b''
                if cls not in refs:refs[cls]=p.add(1,[(ar<<2)|2,p.adds(cls),0])
                tok=0x0A000000|p.add(0xA,[(refs[cls]<<3)|1,p.adds(name),p.addb(b'\0'+enc(n)+sg[rs:re]+this+sg[re:])])
                il=b''.join(b'\xfe\x09'+struct.pack('<H',k) for k in range(n))+b'\x28'+struct.pack('<I',tok)+b'\x2a';loc=0;impl[key]+=1
            else:
                num=len(names);names.append('%d|%s.%s/%d'%(num,cls,name,n))
                il=b'\x20'+struct.pack('<i',num)+b'\x28'+struct.pack('<I',0x0A000000|miss);loc=0
                if void:il+=b'\x2a'
                elif sg[rs]==0x10:il+=b'\x14\x7a'
                else:loc=0x11000000|p.add(0x11,[p.addb(b'\x07\x01'+sg[rs:re])]);il+=b'\x06\x2a'
            bodies.append((i,struct.pack('<HHII',0x3013,max(8,n+1),len(il),loc)+il))
            m[1]&=~0x1000;m[2]&=~0x2000
    for i,m in enumerate(md):
        if not m[0] or not (full(owner[i])+'|*' in blank or full(owner[i])+'|'+p.str(m[3]) in blank):continue
        sg=p.sig(m[4]);q=1
        if sg[0]&0x10:_,q=cint(sg,q)
        cnt,q=cint(sg,q);void=sg[q]==1;il=b'\x2a' if void else b'\x06\x2a'
        loc=0 if void else 0x11000000|p.add(0x11,[p.addb(b'\x07\x01'+sg[q:skip(sg,q)])])
        bodies.append((i,struct.pack('<HHII',0x3013,8,len(il),loc)+il))
    def make(base):
        c=bytearray()
        for i,b in bodies:
            while len(c)%4:c+=b'\0'
            md[i][0]=base+len(c);c+=b
        return c
    open(out,'wb').write(p.save(make));return len(ic)
if __name__=='__main__':
    src,dst,impl_file,extra=sys.argv[1],sys.argv[2],sys.argv[3],sys.argv[4:]
    impl={}
    if os.path.exists(impl_file):impl={l.strip():0 for l in open(impl_file,encoding='utf-8') if l.strip()}
    os.makedirs(dst,exist_ok=True);names=[]
    for f in sorted(os.listdir(src)):
        if f.startswith('UnityEngine') and f.endswith('.dll'):
            n=patch(os.path.join(src,f),os.path.join(dst,f),impl,0,names)
    blank=[l.strip() for l in open(os.path.join(os.path.dirname(os.path.abspath(__file__)),'skip.txt'),encoding='utf-8') if l.strip() and l[0]!='#']
    for f in extra:patch(f,os.path.join(dst,os.path.basename(f)),{},0,names,blank=set(blank))
    open(os.path.join(dst,'missing.txt'),'w',encoding='utf-8').write('\n'.join(names))
    print('engine calls without a body',len(names),'| implemented',sum(1 for v in impl.values() if v),'of',len(impl))
    bad=[k for k,v in impl.items() if not v]
    if bad:print('no such engine call:',*bad[:40],sep='\n  ')
