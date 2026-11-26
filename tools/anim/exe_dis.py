# 중국판 hmzy.exe 구간 디스어셈블 (float·문자열 주석). 사용: python -I exe_dis.py <capstone 경로> hmzy.exe 0x시작 0x끝
import sys,struct,re
sys.path.insert(0,sys.argv[1])
from capstone import *
b=open(sys.argv[2],'rb').read(); base=0x400000
md=Cs(CS_ARCH_X86,CS_MODE_32)
def fl(a):
    o=a-base
    if 0<=o<len(b)-4: return struct.unpack_from('<f',b,o)[0]
def s_at(a):
    o=a-base
    if 0x438000<=o<0x485000:
        t=b[o:o+40].split(b'\0')[0]
        if len(t)>=3 and all(32<=c<127 for c in t): return t.decode()
a0=int(sys.argv[3],16); a1=int(sys.argv[4],16)
for x in md.disasm(b[a0-base:a1-base],a0):
    s=x.op_str; ann=''
    for m in re.findall(r'0x[0-9a-f]{5,}',s):
        v=int(m,16)
        st=s_at(v)
        if st: ann+=f' "{st}"'
        elif 0x838000<=v<0x8d4000 and '[' in s: ann+=f' [{m}]={fl(v):.4g}'
        elif v>0x30000000: ann+=f' f={struct.unpack("<f",struct.pack("<I",v&0xffffffff))[0]:.4g}'
    print(hex(x.address),x.mnemonic,s,ann)
