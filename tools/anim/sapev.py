"""원작 sap 애니 파일에서 클립 길이·프레임 이벤트(atk/combo/run/stop…)를 뽑는다.
사용: python -I tools/anim/sapev.py <출력.txt> <파일.sap>...
이벤트 값 = 클립 길이에 대한 비율 (초 = 비율 × len). 근거: 01.Rebuild/03.원작_동작_분석/01-캐릭터_조작_액션.md
클립 이름 앞 바이트가 숫자인 경우가 있음 (예: m00007 MA_ATK_1 앞 '0') — 앞 글자 검사는 영문자·_ 만.
"""
import re,struct,sys,glob,os
def parse(path):
    b=open(path,'rb').read()
    heads=[(m.start(),m.group().decode()) for m in re.finditer(rb'(?<![A-Za-z_])(?:CA|XA|MA|NA)_[A-Z0-9_]+\x00',b)]
    out=[]
    for k,(o,n) in enumerate(heads):
        n=n.rstrip('\x00')
        fps=struct.unpack_from('<f',b,o+69)[0]; fr=struct.unpack_from('<i',b,o+73)[0]
        if not (5<fps<120 and 0<fr<2000): continue
        end=heads[k+1][0] if k+1<len(heads) else len(b)
        reg=b[o+77:min(end,o+77+3000)]
        slots=[];evs=[]
        for m in re.finditer(rb'[A-Za-z_][A-Za-z0-9_ ]{1,40}\x00',reg):
            t=m.group()[:-1].decode(); p=m.start()
            f=struct.unpack_from('<f',reg,p-4)[0] if p>=4 else None
            if t=='None': continue
            if f is not None and 0<=f<=30 and (f==0 or abs(f)>1e-4):
                evs.append((round(f,3),round(f*fps),t))
            else: slots.append(t)
        out.append((n,fps,fr,round(fr/fps,3),evs,slots))
    return out
if __name__=='__main__':
    for p in sys.argv[2:]:
        with open(sys.argv[1],'a',encoding='utf-8') as o:
            o.write(f'## {os.path.basename(p)}\n')
            for n,fps,fr,ln,evs,slots in parse(p):
                o.write(f"{n}\tfps={fps:g}\tframes={fr}\tlen={ln}\tev={evs}\tslots={slots}\n")
