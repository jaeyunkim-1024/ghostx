import sys,struct,re
sys.path.insert(0,sys.argv[1])
from capstone import Cs,CS_ARCH_X86,CS_MODE_32
b=open(sys.argv[2],'rb').read(); base=0x400000
md=Cs(CS_ARCH_X86,CS_MODE_32)
def fl(v):
    if v in (0,1): return v
    return round(struct.unpack('<f',struct.pack('<I',v))[0],3)
names=sys.argv[3:]
for nm in names:
    for m in re.finditer(re.escape(nm.encode())+b'\x00',b[0x438000:0x485000]):
        o=0x438000+m.start()
        if b[o-1] not in (0,): continue
        va=base+o; pat=struct.pack('<I',va); i=-1
        while True:
            i=b.find(pat,i+1)
            if i<0 or i>0x438000: break
            ref=base+i-1  # push imm32 opcode 0x68 at i-1
            best=None
            for back in range(24,64):
                ins=list(md.disasm(b[i-1-back:i+4],ref-back))
                if ins and ins[-1].address==ref and ins[-1].mnemonic=='push': best=ins;break
            if not best: print(nm,hex(ref),'?');continue
            imms=[int(x.op_str,16) if x.op_str.startswith('0x') else int(x.op_str) for x in best if x.mnemonic=='push' and re.fullmatch(r'(0x)?[0-9a-f]+',x.op_str)]
            imms=imms[:-1]
            # after string: find state push (push 0x..; call 0x4181a0) within next 80 bytes
            after=list(md.disasm(b[i+4:i+120],ref+5))
            call=None;st=None
            for k,x in enumerate(after):
                if x.mnemonic=='call':
                    call=x.op_str
                    if call in ('0x4181a0','0x420be0'):
                        ps=[y for y in after[:k] if y.mnemonic=='push' and y.op_str.startswith('0x')]
                        st=ps[-1].op_str if ps else None
                        break
            tail=imms[-5:]
            print(nm,hex(ref),'args(before name)=',[fl(v) for v in tail],'call',call,'state',st)
        break
