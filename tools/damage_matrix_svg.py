"""피해 배율표(마크다운 표) → 엑셀처럼 칸을 맞춘 SVG 이미지.
사용: python tools/damage_matrix_svg.py <배율표.md> <출력.svg>
색: 100% = 회색, 100% 초과 = 파랑(공격 유리), 100% 미만 = 빨강(공격 불리). 진하기는 배율의 크기(로그) 비례, 300%·33% 에서 최대."""
import math, re, sys

src, out = sys.argv[1], sys.argv[2]
rows = [l for l in open(src, encoding='utf-8').read().splitlines() if l.startswith('|') and not l.startswith('|---')]
header = [c.strip() for c in rows[0].strip('|').split('|')][1:]
data = []
for l in rows[1:]:
    cells = [c.strip() for c in l.strip('|').split('|')]
    m = re.match(r'\*\*(.+)\*\*\s*\((\d+)\)', cells[0])
    data.append((m.group(1), int(m.group(2)), [int(c.rstrip('%')) for c in cells[1:]]))

NEUTRAL, BLUE, RED = (0xef, 0xef, 0xef), (0x25, 0x7d, 0xe0), (0xec, 0x46, 0x47)
def mix(a, b, t): return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))
def lum(c):
    def ch(v):
        v /= 255
        return v / 12.92 if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4
    r, g, b = map(ch, c)
    return 0.2126 * r + 0.7152 * g + 0.0722 * b
def cell_color(p):
    t = min(1.0, abs(math.log(p / 100)) / math.log(3)) * 0.85
    return mix(NEUTRAL, BLUE if p > 100 else RED, t) if p != 100 else NEUTRAL
hexc = lambda c: '#%02x%02x%02x' % c

FONT = "Malgun Gothic, 'Apple SD Gothic Neo', sans-serif"
CW, CH, RW, HH, PAD, TOP = 74, 34, 128, 64, 24, 70
n = len(header)
W = PAD * 2 + RW + CW * n
H = TOP + HH + CH * len(data) + 110
s = [f'<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{H}" viewBox="0 0 {W} {H}" font-family="{FONT}">',
     f'<rect width="{W}" height="{H}" fill="#ffffff"/>',
     f'<text x="{PAD}" y="32" font-size="20" font-weight="700" fill="#191919">병종별 피해 배율 (공격 1회, 기본 공격력 대비)</text>',
     f'<text x="{PAD}" y="54" font-size="13" fill="#666666">행 = 공격하는 병종 (괄호: 기본 공격력) · 열 = 맞는 병종 · 들판, 높이 차·돌격·숲 매복 없음</text>']
x0, y0 = PAD, TOP
# 머리글
s.append(f'<rect x="{x0}" y="{y0}" width="{RW}" height="{HH}" fill="#f7f7f7" stroke="#c8c8c8"/>')
s.append(f'<text x="{x0 + RW - 8}" y="{y0 + 22}" font-size="12" text-anchor="end" fill="#666666">맞는 병종 →</text>')
s.append(f'<text x="{x0 + 8}" y="{y0 + HH - 10}" font-size="12" fill="#666666">공격 병종 ↓</text>')
for j, name in enumerate(header):
    x = x0 + RW + j * CW
    s.append(f'<rect x="{x}" y="{y0}" width="{CW}" height="{HH}" fill="#f7f7f7" stroke="#c8c8c8"/>')
    s.append(f'<text x="{x + CW / 2}" y="{y0 + HH / 2 + 5}" font-size="13" font-weight="700" text-anchor="middle" fill="#191919">{name}</text>')
for i, (name, dmg, vals) in enumerate(data):
    y = y0 + HH + i * CH
    s.append(f'<rect x="{x0}" y="{y}" width="{RW}" height="{CH}" fill="#f7f7f7" stroke="#c8c8c8"/>')
    s.append(f'<text x="{x0 + 10}" y="{y + CH / 2 + 5}" font-size="13" font-weight="700" fill="#191919">{name} <tspan font-weight="400" fill="#666666">({dmg})</tspan></text>')
    for j, p in enumerate(vals):
        x = x0 + RW + j * CW
        c = cell_color(p)
        ink = '#ffffff' if lum(c) < 0.33 else '#191919'
        weight = '700' if p != 100 else '400'
        s.append(f'<rect x="{x}" y="{y}" width="{CW}" height="{CH}" fill="{hexc(c)}" stroke="#ffffff" stroke-width="2"/>')
        s.append(f'<text x="{x + CW / 2}" y="{y + CH / 2 + 5}" font-size="14" font-weight="{weight}" text-anchor="middle" fill="{ink}">{p}%</text>')
# 범례
ly = y0 + HH + CH * len(data) + 26
s.append(f'<text x="{PAD}" y="{ly + 14}" font-size="13" fill="#191919">범례</text>')
for k, p in enumerate([33, 50, 70, 90, 100, 110, 150, 200, 300]):
    x = PAD + 48 + k * 62
    c = cell_color(p)
    ink = '#ffffff' if lum(c) < 0.33 else '#191919'
    s.append(f'<rect x="{x}" y="{ly}" width="58" height="22" fill="{hexc(c)}"/>')
    s.append(f'<text x="{x + 29}" y="{ly + 15}" font-size="12" text-anchor="middle" fill="{ink}">{p}%</text>')
s.append(f'<text x="{PAD + 48}" y="{ly + 42}" font-size="12" fill="#666666">빨강 = 덜 들어감 (공격 불리) · 회색 = 100% · 파랑 = 더 들어감 (공격 유리)</text>')
s.append(f'<text x="{PAD}" y="{ly + 64}" font-size="12" fill="#666666">추가 배율: 창기병 돌격 첫 타 ×3 (창병에는 무효) · 높은 곳에서 ×1.25 / 낮은 곳에서 근접 ×0.8, 원거리 ×0.75 · 숲에서 원거리 피격 ×0.6, 산 ×0.85 · 숲 속 단검병 ×1.3</text>')
s.append('</svg>')
open(out, 'w', encoding='utf-8').write('\n'.join(s))
print(out, W, H)
