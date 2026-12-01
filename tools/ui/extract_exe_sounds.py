"""원작 exe 의 소리 규칙 표를 뽑아 클라 표로 씀 (중국판 hmzy.exe — 한국판 exe 는 보호, 같은 엔진).

사용: python tools/ui/extract_exe_sounds.py      (capstone 필요: pip install capstone)
  - GhostXSoundData/map_bgm.txt   : 맵 번호 → BGM (원작 맵 불러오기 0x553290 안 0x5555ae~0x5569a8)
      "<맵> <곡> <곡 볼륨>" = 그 곡을 처음부터 (0x548c00 은 같은 곡이어도 스트림을 지우고 새로 틂)
      "<맵> stop"           = 곡 끔 (0x548c00(""))
      "<맵> keep"           = 0x548c00 을 안 부름 → 지금 곡 그대로
      뒤에 " loop <이름> <음량>" = 그 맵은 곡 위에 반복 효과음을 한 번 더 겹침 (0x548d70 반복 1 — 다음 맵 불러오기 0x5530c0 → 0x548740 이 내려 멈춤, GxAudio.ApplyMapLoop)
  - GhostXSoundData/mob_sound.txt : 몬스터 모델 번호([+0x598]) · 동작 번호 → 효과음 (원작에 적힌 것만 — 없으면 무음)
      "atk <모델> <n> <3D|2D> <소리> <음량> <최대 거리>"  = 공격 MA_ATK_n 시작 (0x5271c0 → 0x52bad0(2, …, n) 의 0x52c742~ 모델별 표)
      "sign <모델> <n> <3D|2D> <소리> <음량> <최대 거리>" = 예비 MA_SIGN_n 시작 (0x525500 의 0x52561d~ 모델별 표)
      3D = 0x548dc0(이름, 위치, 음량, 최대 거리), 2D = 0x548d70(이름, 0, 음량). 2D 는 최대 거리 0
근거 · 해석: 01.Rebuild/03.원작_동작_분석/10-사운드.md §3 · §6 · §9. 원작 exe 코드를 작은 해석기로 그 갈래만 따라가 호출 인자를 모음 (값 = exe 상수 그대로).
표는 숫자 · 이름만이라 커밋. 맵 목록 = data/maps.csv + data/scene_stage_maps.csv 무대 맵 + 로비 1.
"""
import os, struct, sys

try:
    import capstone
    from capstone.x86 import X86_OP_IMM, X86_OP_REG, X86_OP_MEM
except ImportError:
    sys.exit('capstone 이 없음 → pip install capstone')

HERE = os.path.dirname(os.path.abspath(__file__))
DEV = os.path.normpath(os.path.join(HERE, '..', '..'))
WS = os.path.normpath(os.path.join(DEV, '..', '..'))
EXE = os.path.join(WS, '99.AS-IS Client', 'GhostX Ultimate', 'hmzy.exe')
OUT = os.path.join(DEV, 'client', 'GhostXClient', 'Assets', '_Project', 'Audio', 'Resources', 'GhostXSoundData')
BASE = 0x400000
EMPTY_STR = 0x838bd0   # exe 의 빈 문자열 "" (0x548c00("") = 곡 끔)
MAP_ID = 0x88edb4      # 지금 맵 번호
MODEL_OFS = 0x598      # 몬스터 모델 번호

if not os.path.exists(EXE):
    sys.exit(f'원작 중국판 exe 없음: {EXE}')
D = open(EXE, 'rb').read()
MD = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
MD.detail = True
_cache = {}


def ins_at(a):
    i = _cache.get(a)
    if i is None:
        i = next(MD.disasm(D[a - BASE:a - BASE + 16], a))
        _cache[a] = i
    return i


def u8(a): return D[a - BASE]
def u32(a): return struct.unpack_from('<I', D, a - BASE)[0]
def f32(v): return struct.unpack('<f', struct.pack('<I', v & 0xffffffff))[0]


def cstr(a):
    o = a - BASE
    if not (0 <= o < len(D)):
        return None
    e = D.find(b'\0', o)
    s = D[o:e]
    return s.decode('ascii') if 0 < len(s) < 60 and all(32 <= c < 127 for c in s) else None


def run(start, end, ebp_mem, map_id=0, model=0, max_steps=6000):
    """start~end 를 따라가며 0x548c00 · 0x548dc0 · 0x548d70 호출 인자를 모음. 분기는 정수 비교 · 점프 표만 해석 (rand 는 짝수 갈래)"""
    pc, pushes, out, flags, regs = start, [], [], (0, 0), {}

    def val(i, op):
        if op.type == X86_OP_IMM:
            return op.imm & 0xffffffff
        if op.type == X86_OP_REG:
            return regs.get(i.reg_name(op.reg), 0)
        base = i.reg_name(op.mem.base) if op.mem.base else None
        if base == 'ebp':
            return ebp_mem.get(op.mem.disp, 0)
        if base is None and op.mem.disp == MAP_ID:
            return map_id
        if op.mem.disp == MODEL_OFS:
            return model
        if op.size == 1 and base and not op.mem.index:
            return u8((regs.get(base, 0) + op.mem.disp) & 0xffffffff)
        return None

    for _ in range(max_steps):
        if pc == end:
            return out
        i = ins_at(pc)
        m, ops = i.mnemonic, i.operands
        nxt = pc + i.size
        if m in ('mov', 'movzx'):
            v = val(i, ops[1])
            if ops[0].type == X86_OP_REG:
                regs[i.reg_name(ops[0].reg)] = v or 0
            elif ops[0].type == X86_OP_MEM and ops[0].mem.base and i.reg_name(ops[0].mem.base) == 'ebp':
                ebp_mem[ops[0].mem.disp] = v
        elif m == 'sub' and ops[0].type == X86_OP_REG:
            r = i.reg_name(ops[0].reg)
            regs[r] = (regs.get(r, 0) - val(i, ops[1])) & 0xffffffff
        elif m == 'and' and ops[0].type == X86_OP_REG:
            r = i.reg_name(ops[0].reg)
            regs[r] = regs.get(r, 0) & val(i, ops[1])
            flags = (regs[r], 0)
        elif m == 'cmp':
            a, c = val(i, ops[0]), val(i, ops[1])
            if a is None or c is None:
                raise RuntimeError(f'해석 못 하는 비교 {pc:#x} {i.op_str}')
            flags = (a & 0xffffffff, c & 0xffffffff)
        elif m == 'test':
            flags = (((val(i, ops[0]) or 0) & (val(i, ops[1]) or 0)), 0)
        elif m == 'push':
            pushes.append(val(i, ops[0]) if ops[0].type == X86_OP_IMM else None)
        elif m == 'call':
            t = ops[0].imm if ops[0].type == X86_OP_IMM else None
            if t == 0x548c00:
                name = '' if pushes[-1] == EMPTY_STR else cstr(pushes[-1])
                out.append(('BGM', name, f32(pushes[-2])))
                pushes = []
            elif t == 0x548dc0:   # (이름, 위치, 음량, 최대 거리) — 밀어 넣는 순서: 거리, 음량, (위치), 이름
                out.append(('3D', cstr(pushes[-1]) if pushes[-1] is not None else None, f32(pushes[-2]), f32(pushes[-3])))
                pushes = []
            elif t == 0x548d70:   # (이름, 반복, 음량) — 순서: 음량, 반복, 이름
                out.append(('2D', cstr(pushes[-1]) if pushes[-1] is not None else None, f32(pushes[-3]), 0.0))
                pushes = []
            else:
                regs['eax'] = 0
                regs['al'] = 0
        elif m == 'jmp':
            op = ops[0]
            if op.type == X86_OP_IMM:
                pc = op.imm
                continue
            idx = regs.get(i.reg_name(op.mem.index), 0)
            pc = u32(op.mem.disp + idx * op.mem.scale)
            continue
        elif m.startswith('j'):
            a, c = flags
            sa = a - (1 << 32) if a & 0x80000000 else a
            sc = c - (1 << 32) if c & 0x80000000 else c
            take = {'je': a == c, 'jne': a != c, 'ja': a > c, 'jae': a >= c, 'jb': a < c, 'jbe': a <= c,
                    'jg': sa > sc, 'jge': sa >= sc, 'jl': sa < sc, 'jle': sa <= sc, 'jns': sa >= 0, 'js': sa < 0}[m]
            if take:
                pc = ops[0].imm
                continue
        elif m == 'ret':
            return out
        pc = nxt
    raise RuntimeError(f'끝에 못 닿음 {start:#x}')


def csv_ids(path, col):
    ids = []
    for line in open(path, encoding='utf-8-sig'):
        if line.startswith('#') or not line.strip():
            continue
        cell = line.split(',')[col]
        if cell.isdigit():
            ids.append(int(cell))
    return ids


def fmt(v):
    return ('%.3f' % v).rstrip('0').rstrip('.')


def main():
    os.makedirs(OUT, exist_ok=True)
    # ---- 맵 BGM
    maps = {1}
    maps.update(csv_ids(os.path.join(DEV, 'data', 'maps.csv'), 0))
    maps.update(csv_ids(os.path.join(DEV, 'data', 'scene_stage_maps.csv'), 1))
    lines = ['# 맵 → BGM (원작 중국판 exe 0x553290 안 0x5555ae~0x5569a8 그대로). tools/ui/extract_exe_sounds.py 가 생성 — 손으로 고치지 말 것',
             '# <맵> <곡> <곡 볼륨> = 맵 불러올 때 그 곡을 처음부터 (같은 곡이어도) · <맵> stop = 곡 끔 · <맵> keep = 원작이 BGM 을 안 건드림(지금 곡 그대로)']
    for mid in sorted(maps):
        calls = run(0x5555ae, 0x5569a8, {}, map_id=mid)
        bgm = [c for c in calls if c[0] == 'BGM']
        # 0x5567d6 · 0x556807: 몇 맵은 bgm_11 을 효과음 함수 0x548d70(이름, 반복 1, 0.5)로 한 번 더 겹쳐 틂 → " loop <이름> <음량>"
        loops = ''.join(f' loop {c[1]} {fmt(c[2])}' for c in calls if c[0] == '2D')
        if not bgm:
            lines.append(f'{mid} keep{loops}')
            continue
        _, name, vol = bgm[-1]   # 두 번 부르면 마지막이 남음 (0x548c00 이 앞 스트림을 지움)
        lines.append((f'{mid} stop' if not name else f'{mid} {name} {fmt(vol)}') + loops)
    open(os.path.join(OUT, 'map_bgm.txt'), 'w', encoding='utf-8', newline='\n').write('\n'.join(lines) + '\n')
    print(f'map_bgm.txt: 맵 {len(maps)}개')

    # ---- 몬스터 공격 · 예비 동작 소리
    lines = ['# 몬스터 모델 번호 · 동작 번호 → 효과음 (원작 중국판 exe 그대로 — 여기 없는 조합은 원작도 무음). tools/ui/extract_exe_sounds.py 가 생성 — 손으로 고치지 말 것',
             '# atk  = 공격 MA_ATK_n 시작 (0x5271c0 → 0x52bad0(2) 의 0x52c742~ 모델별 표) · sign = 예비 MA_SIGN_n 시작 (0x525500 의 0x52561d~ 모델별 표)',
             '# <종류> <모델> <n> <3D|2D> <소리> <음량> <최대 거리> — 3D = 0x548dc0 (내 캐릭터와의 거리로 줄이고 최대 거리 밖은 안 냄), 2D = 0x548d70']
    models = list(range(1, 1000)) + [88888]
    n = 0
    for model in models:
        for k in range(0, 10):
            for kind, start, end, mem in (('atk', 0x52c74c, 0x53005b, {8: 2, 0x14: k}),
                                          ('sign', 0x52561d, 0x526fd9, {8: k})):
                for c in run(start, end, dict(mem), model=model):
                    if c[1] is None:
                        raise RuntimeError(f'{kind} 모델 {model} n {k}: 이름이 상수가 아닌 소리 — 해석 확장 필요')
                    lines.append(f'{kind} {model} {k} {c[0]} {c[1]} {fmt(c[2])} {fmt(c[3])}')
                    n += 1
    open(os.path.join(OUT, 'mob_sound.txt'), 'w', encoding='utf-8', newline='\n').write('\n'.join(lines) + '\n')
    print(f'mob_sound.txt: 줄 {n}개')


if __name__ == '__main__':
    main()
