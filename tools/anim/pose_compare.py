import json,struct,sys,math
from array import array
def load(p):
    b=open(p,'rb').read()
    l=struct.unpack('<I',b[12:16])[0]; j=json.loads(b[20:20+l])
    off=20+l; bl=struct.unpack('<I',b[off:off+4])[0]; bin_=b[off+8:off+8+bl]
    return j,bin_
def acc(j,bin_,i):
    a=j['accessors'][i]; bv=j['bufferViews'][a['bufferView']]
    n={'SCALAR':1,'VEC3':3,'VEC4':4}[a['type']]
    o=bv.get('byteOffset',0)+a.get('byteOffset',0)
    arr=struct.unpack_from('<%df'%(a['count']*n),bin_,o)
    return [arr[k*n:(k+1)*n] for k in range(a['count'])]
def clip(j,bin_,name):
    for a in j['animations']:
        if a['name']==name: break
    else: return None
    rot={}
    for ch in a['channels']:
        if ch['target']['path']!='rotation': continue
        s=a['samplers'][ch['sampler']]
        t=[x[0] for x in acc(j,bin_,s['input'])]; v=acc(j,bin_,s['output'])
        rot[ch['target']['node']]=(t,v)
    return rot
def pose(rot,which):
    return {n:(v[0] if which=='first' else v[-1]) for n,(t,v) in rot.items()}
def angle(q1,q2):
    n1=math.sqrt(sum(x*x for x in q1)); n2=math.sqrt(sum(x*x for x in q2))
    d=abs(sum(a*b for a,b in zip(q1,q2))/(n1*n2))
    return math.degrees(2*math.acos(min(1,d)))
def diff(a,b):
    common=set(a)&set(b)
    ds=[angle(a[n],b[n]) for n in common]
    return (round(sum(ds)/len(ds),1), round(max(ds),1)) if ds else None
if __name__=='__main__':
    p=sys.argv[1]; j,bin_=load(p)
    names=[a['name'] for a in j['animations']]
    import re
    for pre in sys.argv[2:]:
        st=clip(j,bin_,pre+'_CA_X_STAND'); rd=clip(j,bin_,pre+'_CA_X_READY')
        if st is None: print(pre,'no X_STAND'); 
        stf=pose(st,'first') if st else None; rdf=pose(rd,'first') if rd else None
        rdl=pose(rd,'last') if rd else None
        if st and rd: print(pre,'READY.first vs STAND.first',diff(rdf,stf),'READY.last vs STAND.first',diff(rdl,stf))
        for n in sorted(x for x in names if x.startswith(pre+'_CA_X_') and re.search(r'_(ATK|JATK|2_ATK|B_ATK)_\d$',x)):
            c=clip(j,bin_,n); last=pose(c,'last'); first=pose(c,'first')
            r=[n[len(pre)+1:], 'last→STAND',diff(last,stf) if st else None, 'last→READY',diff(last,rdf) if rd else None,'first←STAND',diff(first,stf) if st else None,'first←READY',diff(first,rdf) if rd else None]
            print(*r)
