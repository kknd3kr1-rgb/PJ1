"""도전과제 아이콘 18장 (글자 없음, 모두 코드로 그려 외부 그림을 쓰지 않는다). 그림체는 tools/app-icon/icons.py 와 같다.
실행: python -I tools/achievements/icons.py <출력 폴더>
결과: steam/<API이름>_ACHIEVED.png·_UNACHIEVED.png (256×256, 스팀 등록용. 이름 규칙은 스팀 문서),
      game/<소문자 API이름>.png·_off.png (128×128, 게임 안 목록용), sheet.png (한눈에 보기)
API 이름은 Simulation/Play/Achievements.cs 와 같아야 한다 (게임용 파일 이름은 소문자).
"""
import importlib.util
import math
import os
import sys
from multiprocessing import Pool
from PIL import Image, ImageDraw, ImageEnhance

here = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("app_icons", os.path.join(here, "..", "app-icon", "icons.py"))
A = importlib.util.module_from_spec(spec)
spec.loader.exec_module(A)
N, INK = A.N, A.INK
GOLD, STEEL, RED, BLUE = (A.GOLD_HI, A.GOLD_LO), (A.STEEL_HI, A.STEEL_LO), (A.RED_HI, A.RED_LO), (A.BLUE_HI, A.BLUE_LO)
WOOD, STONE, ROOF = ((188, 130, 76), (98, 60, 34)), ((206, 198, 180), (128, 120, 108)), ((112, 116, 128), (52, 54, 66))
GREEN, YELLOW, PURPLE = ((120, 160, 78), (52, 84, 44)), ((250, 206, 70), (170, 118, 24)), ((176, 96, 186), (88, 40, 100))
SNOW, CLOUD = ((244, 246, 250), (176, 186, 204)), ((250, 250, 252), (190, 200, 218))
# 바탕색: 무리마다 하나
FIRST, ECON, WAR, SCOUT, LAND, FOE, HOST = (((58, 74, 104), (22, 26, 42)), ((104, 110, 62), (38, 44, 26)), ((120, 50, 40), (48, 18, 22)),
    ((44, 100, 104), (16, 38, 44)), ((86, 104, 92), (28, 38, 40)), ((92, 62, 112), (34, 22, 46)), ((128, 88, 44), (50, 32, 20)))


def move(pts, dx=0, dy=0, s=1.0, rot=0.0):
    """원점 둘레 도형을 키우고 돌려(도, 시계 방향) 옮긴다."""
    c, n = math.cos(math.radians(rot)), math.sin(math.radians(rot))
    return [(dx + s * (x * c - y * n), dy + s * (x * n + y * c)) for x, y in pts]


def put(im, pts, col, edge=14, **k):
    A.fill(im, move(pts, **k), col[0], col[1], edge=edge)


def box(x0, y0, x1, y1):
    return [(x0, y0), (x1, y0), (x1, y1), (x0, y1)]


def star(r, inner=0.45):
    return [((r if i % 2 == 0 else r * inner) * math.sin(math.pi * i / 5), -(r if i % 2 == 0 else r * inner) * math.cos(math.pi * i / 5)) for i in range(10)]


def shield_pts():
    side = [(200, -230), (200, -20)] + A.curve((200, -20), (180, 150), (0, 270))
    return side + [(-x, y) for x, y in side[::-1]]


def shield(im, col, rim=GOLD, **k):
    put(im, shield_pts(), rim, **k)
    k = dict(k); k["s"] = k.get("s", 1.0) * 0.82
    put(im, shield_pts(), col, edge=8, **k)


def sword(im, blade=STEEL, **k):
    """끝이 위, 손잡이가 아래인 칼."""
    put(im, [(0, -430), (44, -350), (44, 170), (-44, 170), (-44, -350)], blade, **k)
    put(im, box(-7, -330, 7, 150), (blade[1], blade[1]), edge=0, **k)
    put(im, box(-26, 200, 26, 360), WOOD, edge=12, **k)
    put(im, box(-130, 160, 130, 214), GOLD, edge=12, **k)
    put(im, A.circle(0, 376, 40), GOLD, edge=12, **k)


def spear(im, **k):
    put(im, box(-16, -300, 16, 420), WOOD, edge=10, **k)
    put(im, [(0, -430), (52, -320), (24, -240), (-24, -240), (-52, -320)], STEEL, edge=12, **k)


def flag(im, col, **k):
    put(im, box(-14, -260, 14, 300), WOOD, edge=10, **k)
    put(im, A.curve((14, -250), (120, -300), (300, -230)) + [(240, -140), (300, -40)] + A.curve((300, -40), (130, -100), (14, -50)), col, edge=12, **k)


def keep(im, **k):
    """돌벽 위에 두 겹 기와지붕을 얹은 성루."""
    put(im, [(-170, 40), (170, 40), (200, 260), (-200, 260)], STONE, **k)
    put(im, [(-52, 260), (-52, 150), (0, 108), (52, 150), (52, 260)], (INK, INK), edge=0, **k)
    put(im, box(-140, -60, 140, 40), RED, edge=10, **k)
    put(im, [(-120, -90), (120, -90), (236, 10), (-236, 10)], ROOF, **k)
    put(im, box(-84, -170, 84, -90), RED, edge=10, **k)
    put(im, [(-50, -250), (50, -250), (170, -140), (-170, -140)], ROOF, **k)


def soldier(im, col, **k):
    put(im, A.curve((-74, 130), (-80, -20), (0, -30)) + A.curve((0, -30), (80, -20), (74, 130)), col, edge=12, **k)
    put(im, A.circle(0, -70, 54), ((238, 204, 166), (190, 146, 108)), edge=12, **k)
    put(im, [(-66, -72), (-40, -132), (0, -164), (40, -132), (66, -72)], STEEL, edge=12, **k)


def laurel(im, **k):
    for sx in (-1, 1):
        for i in range(8):
            deg = 186 - i * 22
            a = math.radians(deg)
            x, y = 330 * math.sin(a), -330 * math.cos(a)
            leaf = move(A.curve((0, -74), (46, 0), (0, 74)) + A.curve((0, 74), (-46, 0), (0, -74)), x, y, 1.12, deg - 90 + (28 if i % 2 else -10))
            put(im, [(sx * px, py) for px, py in leaf], GOLD, edge=10, **k)


def peak(im, pts, col=STONE, snow=None, **k):
    put(im, pts, col, **k)
    if snow:
        put(im, snow, SNOW, edge=0, **k)


def cloud(im, **k):
    lumps = ((-230, 20, 70), (-120, -30, 100), (20, -60, 120), (150, -10, 92), (246, 30, 62))
    for x, y, r in lumps:
        put(im, A.circle(x, y, r + 12), (INK, INK), edge=0, **k)
    put(im, box(-262, 18, 272, 104), (INK, INK), edge=0, **k)
    for x, y, r in lumps:
        put(im, A.circle(x, y, r), CLOUD, edge=0, **k)
    put(im, box(-250, 20, 260, 92), (CLOUD[1], CLOUD[1]), edge=0, **k)


def house(im, wall=STONE, roof=ROOF, **k):
    put(im, box(-80, -10, 80, 90), wall, edge=12, **k)
    put(im, [(-60, -90), (60, -90), (124, 4), (-124, 4)], roof, edge=12, **k)


# ── 도전과제마다 한 장 ─────────────────────────────

def form_up(im):          # 쐐기꼴로 선 병사들
    for row, (y, xs) in enumerate(((330, (512,)), (530, (392, 632)), (740, (272, 512, 752)))):
        for x in xs:
            soldier(im, BLUE if row else RED, dx=x, dy=y, s=1.06)


def first_victory(im):    # 월계관 안의 깃발
    laurel(im, dx=512, dy=520)
    flag(im, RED, dx=420, dy=510, s=0.98)


def breadbasket(im):      # 목책 뒤의 밀 이삭
    for x, rot, y in ((330, -16, 520), (694, 16, 520), (512, 0, 470)):
        put(im, box(-10, -200, 10, 330), YELLOW, edge=8, dx=x, dy=y, rot=rot)
        for i in range(5):
            for sx in (-1, 1):
                g = A.curve((0, -50), (34, 0), (0, 50)) + A.curve((0, 50), (-34, 0), (0, -50))
                put(im, move(g, sx * 40, -190 + i * 66, 1, sx * 28), YELLOW, edge=8, dx=x, dy=y, rot=rot)
        put(im, A.curve((0, -60), (36, 0), (0, 54)) + A.curve((0, 54), (-36, 0), (0, -60)), YELLOW, edge=8, dx=x, dy=y - 260 * math.cos(math.radians(rot)) + 0, rot=rot) if rot == 0 else None
    for i in range(6):
        put(im, [(-52, 0), (0, -70), (52, 0), (52, 220), (-52, 220)], WOOD, dx=222 + i * 116, dy=690, edge=12)
    put(im, box(150, 770, 874, 812), WOOD, edge=10)


def honed_army(im):       # 날을 세운 칼과 두 단계 표시
    sword(im, dx=512, dy=520, s=0.9)
    for sx in (-1, 1):
        for y in (430, 580):
            put(im, [(-86, 40), (0, -46), (86, 40), (86, 104), (0, 18), (-86, 104)], GOLD, dx=512 + sx * 236, dy=y, edge=12)


def battle_hardened(im):  # 별 셋을 단 방패
    shield(im, RED, dx=512, dy=520, s=1.42)
    for x, y, r in ((512, 380, 100), (400, 540, 82), (624, 540, 82)):
        put(im, star(r), GOLD, dx=x, dy=y, edge=10)


def master_of_the_field(im):   # 엇갈린 칼 위의 관
    sword(im, dx=512, dy=590, s=0.82, rot=48)
    sword(im, dx=512, dy=590, s=0.82, rot=-48)
    put(im, [(-230, -120), (-116, 0), (0, -170), (116, 0), (230, -120), (190, 130), (-190, 130)], GOLD, dx=512, dy=380)
    for x, y in ((-230, -132), (0, -184), (230, -132)):
        put(im, A.circle(x, y, 34), RED, dx=512, dy=380, edge=10)


def blind_the_enemy(im):  # 칼자국이 난 눈
    put(im, A.curve((-340, 0), (0, -330), (340, 0)) + A.curve((340, 0), (0, 330), (-340, 0)), SNOW, dx=512, dy=512)
    put(im, A.circle(0, 0, 138), RED, dx=512, dy=512, edge=12)
    put(im, A.circle(0, 0, 62), (INK, INK), dx=512, dy=512, edge=0)
    put(im, [(0, -470), (46, 0), (0, 470), (-46, 0)], STEEL, dx=512, dy=512, rot=42, s=0.86)


def severed_supply(im):   # 식량 수레를 내리친 도끼
    for x in (-130, 0, 130):
        put(im, A.curve((-80, 60), (-110, -110), (0, -120)) + A.curve((0, -120), (110, -110), (80, 60)), YELLOW, dx=500 + x, dy=520, edge=12)
    put(im, [(-300, 0), (300, 0), (260, 130), (-260, 130)], WOOD, dx=500, dy=560)
    put(im, box(200, -16, 400, 20), WOOD, dx=480, dy=600, edge=10)
    for x in (-150, 150):
        put(im, A.circle(0, 0, 118), WOOD, dx=500 + x, dy=740)
        put(im, A.circle(0, 0, 76), ((70, 46, 30), (44, 28, 20)), dx=500 + x, dy=740, edge=8)
        for a in range(0, 180, 45):
            put(im, box(-76, -9, 76, 9), WOOD, dx=500 + x, dy=740, rot=a, edge=0)
        put(im, A.circle(0, 0, 26), GOLD, dx=500 + x, dy=740, edge=8)
    put(im, box(-20, -300, 20, 230), WOOD, dx=600, dy=420, rot=38, s=0.76, edge=12)
    put(im, A.curve((-24, -210), (-150, -250), (-220, -330)) + A.curve((-220, -330), (-290, -170), (-210, -30)) + A.curve((-210, -30), (-140, -100), (-24, -110)), STEEL, dx=600, dy=420, rot=38, s=0.76)


def lifeline(im):         # 길로 이어진 일곱 거점
    hub, nodes = (512, 500), [(512 + 312 * math.sin(math.radians(a)), 512 + 312 * math.cos(math.radians(a))) for a in range(30, 390, 60)]
    d = ImageDraw.Draw(im)
    for w, col in ((58, INK), (34, (222, 184, 120))):
        for p in nodes:
            d.line([hub, p], fill=col + (255,), width=w)
    for x, y in nodes:
        house(im, dx=x, dy=y, s=0.82)
    keep(im, dx=512, dy=500, s=0.62)


def holding_the_keys(im): # 두 벼랑 사이 길목의 깃발
    put(im, [(380, 860), (470, 470), (560, 470), (650, 860)], ((226, 190, 130), (166, 122, 70)))
    for f in (lambda p: p, A.mirror):
        A.fill(im, f([(120, 862), (150, 420), (250, 250), (350, 330), (452, 520), (400, 862)]), *STONE)
        A.fill(im, f([(120, 862), (138, 600), (240, 560), (330, 690), (400, 862)]), *GREEN, edge=8)
    flag(im, YELLOW, dx=476, dy=480, s=0.94)


def hold_the_hill(im):    # 산봉우리를 새긴 방패 (게임 안 언덕 지킴 표시와 같은 문장)
    shield(im, YELLOW, rim=STEEL, dx=512, dy=500, s=1.46)
    put(im, [(-214, 120), (-60, -120), (30, 6), (92, -56), (214, 120)], ((58, 50, 44), INK), dx=512, dy=520, edge=0)
    put(im, [(-60, -120), (-6, -44), (-40, -20), (-68, -46), (-104, -30), (-106, -48)], SNOW, dx=512, dy=520, edge=0)


def castle_in_the_clouds(im):  # 구름 위로 솟은 산성
    peak(im, [(150, 860), (400, 520), (624, 520), (874, 860)], STONE)
    keep(im, dx=512, dy=400, s=1.02)
    cloud(im, dx=330, dy=760, s=0.86)
    cloud(im, dx=716, dy=800, s=0.72)


def worthy_opponent(im):  # 맞부딪친 두 칼
    sword(im, dx=512, dy=560, s=0.98, rot=38, blade=((190, 212, 250), (70, 100, 176)))
    sword(im, dx=512, dy=560, s=0.98, rot=-38, blade=((250, 196, 184), (176, 66, 54)))
    put(im, star(130, 0.4), YELLOW, dx=512, dy=560, edge=10)


def seasoned_commander(im):    # 깃 달린 장수 투구
    for sx in (-1, 1):
        put(im, [(sx * x, y) for x, y in A.curve((90, -120), (330, -190), (330, -400)) + A.curve((330, -400), (180, -300), (40, -230))], GOLD, dx=512, dy=560)
    put(im, A.curve((-250, 40), (-240, -290), (0, -300)) + A.curve((0, -300), (240, -290), (250, 40)), STEEL, dx=512, dy=560)
    for sx in (-1, 1):
        put(im, [(sx * 150, 60), (sx * 300, 70), (sx * 320, 290), (sx * 170, 300)], RED, dx=512, dy=560)
        for y in (140, 215):
            put(im, [(sx * 156, y), (sx * 312, y), (sx * 314, y + 18), (sx * 158, y + 18)], GOLD, dx=512, dy=560, edge=0)
    put(im, [(-160, 60), (160, 60), (140, 270), (0, 330), (-140, 270)], ((46, 34, 34), (20, 16, 20)), dx=512, dy=560)
    for sx in (-1, 1):
        put(im, [(sx * 26, 156), (sx * 112, 130), (sx * 104, 164), (sx * 32, 182)], GOLD, dx=512, dy=560, edge=0)
    put(im, [(-290, 20), (290, 20), (320, 96), (0, 66), (-320, 96)], GOLD, dx=512, dy=560)
    put(im, star(96), YELLOW, dx=512, dy=440, edge=10)


def against_all_odds(im): # 세 방향에서 겨눈 창 앞의 방패
    for rot in (180, 60, -60):   # 창끝이 가운데를 본다
        a = math.radians(rot)
        at = dict(dx=512 - 178 * math.sin(a), dy=590 + 178 * math.cos(a), rot=rot)
        put(im, box(-18, 130, 18, 236), WOOD, edge=10, **at)
        put(im, [(0, 0), (66, 104), (30, 168), (-30, 168), (-66, 104)], STEEL, edge=12, **at)
        put(im, box(-34, 160, 34, 190), RED, edge=8, **at)
    shield(im, BLUE, dx=512, dy=582, s=0.66)
    put(im, star(72), GOLD, dx=512, dy=568, edge=8)


def not_over_yet(im):     # 폐허 뒤로 떠오르는 해와 다시 선 깃발
    for i in range(9):
        put(im, [(-34, -290), (34, -290), (14, -400), (-14, -400)], YELLOW, dx=512, dy=600, rot=-88 + i * 22, edge=8)
    put(im, A.circle(0, 0, 250), ((255, 214, 110), (222, 104, 48)), dx=512, dy=600)
    flag(im, BLUE, dx=500, dy=500, s=0.92)
    put(im, [(150, 870), (150, 640), (220, 610), (270, 690), (340, 640), (390, 740), (480, 770), (600, 750), (650, 660), (720, 700), (770, 600), (874, 660), (874, 870)], STONE)
    for x, y, w in ((200, 760, 90), (330, 800, 100), (560, 812, 110), (720, 776, 100)):
        put(im, box(0, 0, w, 14), ((96, 88, 80), (96, 88, 80)), dx=x, dy=y, edge=0)


def mighty_host(im):      # 창을 세운 병사 물결
    for x in range(190, 880, 92):
        spear(im, dx=x, dy=470, s=0.62)
    flag(im, RED, dx=440, dy=400, s=0.86)
    for y, xs, s in ((560, range(196, 880, 126), 0.8), (690, range(260, 800, 126), 0.94), (806, range(196, 880, 158), 0.94)):
        for x in xs:
            soldier(im, BLUE, dx=x, dy=y, s=s)


def eight_thousand_strong(im): # 네 팀 색 깃발이 마주한 전장
    put(im, [(512, 200), (900, 540), (512, 880), (124, 540)], GREEN)
    d = ImageDraw.Draw(im)
    d.line([(318, 370), (706, 710)], fill=INK + (255,), width=16)
    d.line([(706, 370), (318, 710)], fill=INK + (255,), width=16)
    for x, y, col in ((490, 350, YELLOW), (250, 500, BLUE), (724, 500, RED), (490, 690, PURPLE)):
        flag(im, col, dx=x - 40, dy=y - 10, s=0.62)


ICONS = [("form_up", FIRST, form_up), ("first_victory", FIRST, first_victory), ("breadbasket", ECON, breadbasket), ("honed_to_perfection", ECON, honed_army),
         ("battle_hardened", WAR, battle_hardened), ("master_of_the_field", WAR, master_of_the_field), ("blind_the_enemy", SCOUT, blind_the_enemy),
         ("severed_supply", SCOUT, severed_supply), ("lifeline", SCOUT, lifeline), ("holding_the_keys", LAND, holding_the_keys), ("hold_the_hill", LAND, hold_the_hill),
         ("castle_in_the_clouds", LAND, castle_in_the_clouds), ("worthy_opponent", FOE, worthy_opponent), ("seasoned_commander", FOE, seasoned_commander),
         ("against_all_odds", FOE, against_all_odds), ("not_over_yet", FOE, not_over_yet), ("a_mighty_host", HOST, mighty_host), ("eight_thousand_strong", HOST, eight_thousand_strong)]


def off(im):
    """못 땄을 때: 회색으로, 조금 어둡고 흐리게."""
    a = im.getchannel("A")
    g = ImageEnhance.Brightness(ImageEnhance.Contrast(im.convert("L")).enhance(0.85)).enhance(1.0).convert("RGBA")
    g.putalpha(a)
    return g


def render(i):
    _, back, draw = ICONS[i]
    glyph, _ = A.layer()
    draw(glyph)
    return A.shadowed(A.plate(*back), glyph).resize((512, 512), Image.LANCZOS)


def main():
    out = sys.argv[1]
    for d in ("steam", "game"):
        os.makedirs(os.path.join(out, d), exist_ok=True)
    sheet = Image.new("RGB", (6 * 250 + 20, 3 * 330 + 20), (44, 46, 52))
    with Pool(3) as pool:
        images = pool.map(render, range(len(ICONS)))
    for i, (name, _, _) in enumerate(ICONS):
        im = images[i]
        gray = off(im)
        size = lambda p, s: p.resize((s, s), Image.LANCZOS)
        size(im, 256).save(os.path.join(out, "steam", f"{name.upper()}_ACHIEVED.png"), optimize=True)
        size(gray, 256).save(os.path.join(out, "steam", f"{name.upper()}_UNACHIEVED.png"), optimize=True)
        size(im, 128).save(os.path.join(out, "game", f"{name}.png"), optimize=True)
        size(gray, 128).save(os.path.join(out, "game", f"{name}_off.png"), optimize=True)
        x, y = 20 + i % 6 * 250, 20 + i // 6 * 330
        for p, s, dx, dy in ((im, 230, 0, 0), (im, 64, 0, 240), (im, 32, 74, 240), (gray, 64, 130, 240)):
            t = size(p, s)
            sheet.paste(t, (x + dx, y + dy), t)
    sheet.save(os.path.join(out, "sheet.png"))


if __name__ == "__main__":
    main()
