"""반복 동작 클립의 끝 → 처음 이음(1프레임)을 glb 에 되살린다.

원인 (2026-11-30 달리기 끊김 조사):
  원작 sap 은 키 시각을 클립 비율(0 ~ (n-1)/n)로 들고 있고 클립 길이 = 프레임 수 n / fps 30
  (예 CA_RUN 18프레임 = 0.60초 — 01-캐릭터_조작_액션.md §2 "달리기 주기"). 변환기 smd2gltf.py 는 키만 옮겨서
  glb 마지막 키 = (n-1)/30 (CA_RUN 0.5667초). Unity 레거시 클립 길이 = 마지막 키 시각이라
  반복할 때 마지막 키 → 첫 키 한 칸(1/30초)이 0초에 건너뛰어짐 → 한 바퀴마다 자세가 한 칸 툭 튐
  (여 CA_RUN: 왼발 31° · 왼팔 25° · 오른 허벅지 21° 가 한 프레임에) + 주기가 원작보다 1/30초 짧음.

고침: 지정한 반복 클립이 열려 있으면(이미 닫힌 클립은 그대로 — is_closed) 모든 채널에 키 하나를 덧붙임 —
  시각 = 마지막 키 + 그 클립 키 간격(보통 1/30, anim_fill 빌림+변형은 (1/30)/배율), 값 = 첫 키
  (회전은 마지막 키와 같은 반구로 부호 맞춤). → Unity 클립 길이 = n/30 = 원작 길이, 끝 → 처음이 1/30초 동안 이어짐.
  (원작 엔진이 이 마지막 칸을 보간하는지 멈춰 두는지는 미확인 — 길이 n/30 은 확인, 보간은 추정)

이미 고친 클립은 glb asset.extras.gx_loop_closed 에 이름을 남겨 다시 돌려도 두 번 붙이지 않음.
사용: python tools/anim/glb_loop_close.py (numpy 필요 — -I 로는 사용자 site-packages 의 numpy 를 못 찾음) [--names 정규식] [--dry] <파일.glb>...
  기본 정규식 = 캐릭터 반복 동작 (AnimClipPicker.IsLoop 종류: CA_STAND · CA_RUN · CA_X_STAND · CA_X_READY · CA_X_RUN)
"""
import argparse
import json
import re
import struct
import sys

import numpy as np

FPS = 30.0
DEFAULT_NAMES = r'^c\d{5}_CA_(STAND|RUN|X_STAND|X_READY|X_RUN)$'
COMP_FLOAT = 5126
NCOMP = {'SCALAR': 1, 'VEC3': 3, 'VEC4': 4}


def read_glb(path):
    d = open(path, 'rb').read()
    magic, ver, total = struct.unpack('<III', d[:12])
    if magic != 0x46546C67 or ver != 2:
        raise ValueError(f'glb 2.0 아님: {path}')
    jl, jt = struct.unpack('<II', d[12:20])
    j = json.loads(d[20:20 + jl].decode('utf-8'))
    bo = 20 + jl
    bl, bt = struct.unpack('<II', d[bo:bo + 8])
    if bt != 0x004E4942:
        raise ValueError(f'BIN 청크 없음: {path}')
    return j, bytearray(d[bo + 8:bo + 8 + bl])


def write_glb(path, j, b):
    js = json.dumps(j, ensure_ascii=False, separators=(',', ':')).encode('utf-8')
    js += b' ' * ((4 - len(js) % 4) % 4)
    b = bytes(b) + b'\0' * ((4 - len(b) % 4) % 4)
    total = 12 + 8 + len(js) + 8 + len(b)
    with open(path, 'wb') as f:
        f.write(struct.pack('<III', 0x46546C67, 2, total))
        f.write(struct.pack('<II', len(js), 0x4E4F534A)); f.write(js)
        f.write(struct.pack('<II', len(b), 0x004E4942)); f.write(b)


def get_acc(j, b, i):
    a = j['accessors'][i]
    if a.get('componentType') != COMP_FLOAT or a.get('sparse'):
        raise ValueError(f'accessor {i}: float 아님/sparse')
    v = j['bufferViews'][a['bufferView']]
    if v.get('byteStride') not in (None, 0, 4 * NCOMP[a['type']]):
        raise ValueError(f'accessor {i}: stride {v.get("byteStride")}')
    n = NCOMP[a['type']]
    off = v.get('byteOffset', 0) + a.get('byteOffset', 0)
    arr = np.frombuffer(bytes(b[off:off + a['count'] * n * 4]), dtype='<f4').copy()
    return arr.reshape(a['count'], n) if n > 1 else arr


def add_acc(j, b, arr, typ, minmax=False):
    while len(b) % 4:
        b.append(0)
    raw = np.ascontiguousarray(arr, dtype='<f4').tobytes()
    j['bufferViews'].append(dict(buffer=0, byteOffset=len(b), byteLength=len(raw)))
    b.extend(raw)
    acc = dict(bufferView=len(j['bufferViews']) - 1, componentType=COMP_FLOAT,
               count=int(arr.shape[0]), type=typ)
    if minmax:
        flat = arr.reshape(arr.shape[0], -1)
        acc['min'] = [float(x) for x in flat.min(axis=0)]
        acc['max'] = [float(x) for x in flat.max(axis=0)]
    j['accessors'].append(acc)
    return len(j['accessors']) - 1


def is_closed(j, b, a, deg_tol=0.1, pos_tol=1e-3):
    """모든 채널의 마지막 키 ≈ 첫 키(회전 0.1° · 위치 1mm 안)면 이미 닫힌 반복
    (anim_fill 빌림+변형 클립 — 08-애니_없는_모델_처리.md, 변형 뒤 반올림으로 0.04° 남는 것 포함)"""
    for s in a['samplers']:
        v = get_acc(j, b, s['output'])
        if len(v) < 2:
            return False
        if v.shape[1] == 4:
            q0, q1 = v[0] / np.linalg.norm(v[0]), v[-1] / np.linalg.norm(v[-1])
            ang = np.degrees(2 * np.arccos(min(1.0, abs(float(np.dot(q0, q1))))))
            if ang > deg_tol:
                return False
        elif np.abs(v[-1] - v[0]).max() > pos_tol:
            return False
    return True


def close_anim(j, b, a):
    """돌려줌: (덧붙인 시각, 채널 수, 키 간격). 키 간격이 고르지 않으면 ValueError.
    키 간격 = 보통 원작 1/30. anim_fill 의 빌림+변형 반복 클립은 원작 클립을 배율(×0.88~1.12)로 늘인 것이라
    간격이 (1/30)/배율 로 고름 → 같은 간격 한 칸이 원작 n/30 규칙을 배율만큼 늘인 끝 → 처음 칸"""
    samplers = a['samplers']
    ins = sorted({s['input'] for s in samplers})
    times = {i: get_acc(j, b, i) for i in ins}
    last = max(float(t[-1]) for t in times.values())
    steps = []
    for i, t in times.items():
        if len(t) < 2:
            raise ValueError(f'키 {len(t)}개')
        d = np.diff(t)
        if d.max() - d.min() > 1e-3:
            raise ValueError(f'키 간격이 고르지 않음 (최소 {d.min():.4f} 최대 {d.max():.4f})')
        if abs(float(t[-1]) - last) > 1e-4:
            raise ValueError(f'채널마다 마지막 키 시각이 다름 ({float(t[-1]):.4f} vs {last:.4f})')
        steps.append(float(d.mean()))
    step = float(np.mean(steps))
    if max(steps) - min(steps) > 1e-3:
        raise ValueError(f'채널마다 키 간격이 다름 ({min(steps):.4f} ~ {max(steps):.4f})')
    close_t = last + step
    new_in = {i: add_acc(j, b, np.append(t, np.float32(close_t)).astype('<f4'), 'SCALAR', minmax=True)
              for i, t in times.items()}
    for s in samplers:
        if s.get('interpolation', 'LINEAR') != 'LINEAR':
            raise ValueError(f'보간 {s.get("interpolation")} (LINEAR 만 처리)')
        v = get_acc(j, b, s['output'])
        first = v[0].copy()
        path_rot = v.shape[1] == 4
        if path_rot and float(np.dot(v[-1], first)) < 0:
            first = -first   # 같은 반구 — 성분 보간이 반 바퀴 돌지 않게
        nv = np.vstack([v, first[None, :]])
        s['output'] = add_acc(j, b, nv, j['accessors'][s['output']]['type'])
        s['input'] = new_in[s['input']]
    return close_t, len(a['channels']), step


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--names', default=DEFAULT_NAMES)
    ap.add_argument('--dry', action='store_true')
    ap.add_argument('files', nargs='+')
    o = ap.parse_args()
    rx = re.compile(o.names)
    bad = 0
    for p in o.files:
        j, b = read_glb(p)
        if len(j.get('buffers', [])) != 1 or 'uri' in j['buffers'][0]:
            print(f'[오류] {p}: 버퍼가 glb 안 BIN 하나가 아님 — 건너뜀'); bad += 1; continue
        extras = j.setdefault('asset', {}).setdefault('extras', {})
        done = set(extras.get('gx_loop_closed', []))
        changed = []
        for a in j.get('animations', []):
            n = a.get('name', '')
            if not rx.search(n) or n in done:
                continue
            try:
                if is_closed(j, b, a):
                    print(f'  {n}: 이미 닫힌 반복 (마지막 키 = 첫 키) — 그대로'); continue
                t, nch, step = close_anim(j, b, a)
            except ValueError as e:
                print(f'[오류] {p} {n}: {e} — 건너뜀'); bad += 1; continue
            changed.append(n)
            print(f'  {n}: 채널 {nch} · 키 간격 {step:.4f} · 클립 길이 {t - step:.4f} → {t:.4f}초')
        if not changed:
            print(f'{p}: 고칠 클립 없음 (이미 고침 {len(done)}개)'); continue
        if o.dry:
            print(f'{p}: {len(changed)}개 고칠 수 있음 (--dry, 저장 안 함)'); continue
        extras['gx_loop_closed'] = sorted(done | set(changed))
        j['buffers'][0]['byteLength'] = len(b)
        write_glb(p, j, b)
        print(f'{p}: {len(changed)}개 반복 클립 이음 고침 · 저장')
    sys.exit(1 if bad else 0)


if __name__ == '__main__':
    main()
