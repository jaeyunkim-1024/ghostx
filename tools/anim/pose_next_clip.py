import sys,re
sys.path.insert(0,sys.argv[1])
from pose_compare import load,clip,pose,diff
j,b=load(sys.argv[2])
names=[a['name'] for a in j['animations']]
for pre in sys.argv[3:]:
    own=[n for n in names if n.startswith(pre+'_') or n.startswith(pre[:2]+'000'+'0_')]
    firsts={}; lasts={}
    for n in own:
        c=clip(j,b,n)
        if not c: continue
        firsts[n]=pose(c,'first'); lasts[n]=pose(c,'last')
    for n in sorted(x for x in own if x.startswith(pre) and re.search(r'_X_(ATK|JATK|2_ATK|B_ATK)_\d$|_X_(ARMS|PET|STAND|READY)$',x)):
        L=lasts[n]
        best=sorted(((diff(L,f)[0],m) for m,f in firsts.items() if diff(L,f)),key=lambda x:x[0])[:3]
        print(n[len(pre)+1:],'->',[(m.split('_',1)[1],d) for d,m in best])
