"""게임 아이콘 시안 (글자 없음, 모두 코드로 그려 외부 그림을 쓰지 않는다).
실행: python -I icons.py <출력 폴더>
결과: icon_<이름>_512.png·_256.png·.ico·_184.jpg 와 한눈에 보는 icon_sheet.png
"""
import math, os, sys
from PIL import Image, ImageDraw, ImageFilter

N = 1024
INK, GOLD, GOLD_HI, GOLD_LO = (24, 20, 22), (201, 152, 72), (246, 212, 134), (128, 86, 36)
RED, RED_HI, RED_LO = (164, 40, 34), (206, 66, 50), (104, 22, 24)
BLUE, BLUE_HI, BLUE_LO = (36, 66, 140), (66, 108, 196), (20, 36, 84)
STEEL, STEEL_HI, STEEL_LO = (142, 150, 164), (222, 228, 236), (76, 82, 96)


def layer():
    im = Image.new("RGBA", (N, N), (0, 0, 0, 0))
    return im, ImageDraw.Draw(im)


def grad(top, bottom):
    g = Image.new("RGB", (1, N))
    for y in range(N):
        t = y / (N - 1)
        g.putpixel((0, y), tuple(round(a + (b - a) * t) for a, b in zip(top, bottom)))
    return g.resize((N, N))


def fill(im, pts, top, bottom, edge=14, y0=None, y1=None):
    """다각형을 위아래 그러데이션으로 칠하고 먹 테두리를 두른다."""
    mask = Image.new("L", (N, N), 0)
    ImageDraw.Draw(mask).polygon(pts, fill=255)
    ys = [p[1] for p in pts]
    a, b = int(min(ys) if y0 is None else y0), int(max(ys) if y1 is None else y1)
    g = Image.new("RGB", (N, N), bottom)
    g.paste(grad(top, bottom).resize((N, max(1, b - a))), (0, a))
    im.paste(g, (0, 0), mask)
    if edge:
        d = ImageDraw.Draw(im)
        d.line(list(pts) + [pts[0], pts[1]], fill=INK + (255,), width=edge, joint="curve")


def circle(cx, cy, r, n=96):
    return [(cx + r * math.cos(2 * math.pi * i / n), cy + r * math.sin(2 * math.pi * i / n)) for i in range(n)]


def curve(p0, p1, p2, n=24):
    return [((1 - t) ** 2 * p0[0] + 2 * t * (1 - t) * p1[0] + t * t * p2[0],
             (1 - t) ** 2 * p0[1] + 2 * t * (1 - t) * p1[1] + t * t * p2[1]) for t in (i / n for i in range(n + 1))]


def mirror(pts):
    return [(N - x, y) for x, y in pts]


def plate(top, bottom):
    """둥근 네모 바탕 + 청동 테두리 (HUD 틀과 같은 인상)."""
    im, _ = layer()
    for inset, a, b in ((16, INK, INK), (30, GOLD_HI, GOLD_LO), (62, INK, INK), (76, top, bottom)):
        mask = Image.new("L", (N, N), 0)
        ImageDraw.Draw(mask).rounded_rectangle((inset, inset, N - inset, N - inset), 190 - inset, fill=255)
        im.paste(grad(a, b), (0, 0), mask)
    glow = Image.new("L", (N, N), 0)
    ImageDraw.Draw(glow).ellipse((212, 172, 812, 772), fill=90)
    glow = glow.filter(ImageFilter.GaussianBlur(120))
    im.paste(Image.new("RGB", (N, N), (255, 226, 170)), (0, 0), glow)
    return im


def shadowed(base, top):
    a = top.getchannel("A").filter(ImageFilter.GaussianBlur(16))
    sh = Image.new("RGBA", (N, N), (0, 0, 0, 0))
    sh.paste((0, 0, 0, 170), (14, 22), a)
    clip = Image.new("L", (N, N), 0)
    ImageDraw.Draw(clip).rounded_rectangle((76, 76, N - 76, N - 76), 114, fill=255)
    empty = Image.new("RGBA", (N, N), (0, 0, 0, 0))
    base.alpha_composite(Image.composite(sh, empty, clip))
    base.alpha_composite(top)
    return base


def helmet():
    """찰갑 투구 정면: 뾰족한 쇠 투구, 붉은 술, 옆 드림, 그늘 속 얼굴."""
    im, d = layer()
    # 술
    left = curve((500, 250), (372, 236), (388, 168)) + curve((388, 168), (470, 160), (512, 88))
    fill(im, left + mirror(left)[::-1], RED_HI, RED_LO)
    # 드림 (옆과 목을 덮는 찰갑)
    flap = [(300, 520), (226, 700), (214, 860), (400, 900), (424, 640)]
    for pts in (flap, mirror(flap)):
        fill(im, pts, (150, 52, 40), (84, 26, 26))
    d = ImageDraw.Draw(im)
    for k in range(3):
        y = 640 + k * 82
        for flip in (False, True):
            seg = [(244 - k * 8, y), (408 - k * 3, y + 16)]
            d.line(mirror(seg) if flip else seg, fill=GOLD + (255,), width=18)
    # 얼굴 그늘과 눈빛
    fill(im, [(384, 560), (640, 560), (626, 800), (512, 890), (398, 800)], (46, 34, 34), (20, 16, 20))
    eye = [(424, 664), (492, 690), (488, 712), (432, 700)]
    for pts in (eye, mirror(eye)):
        fill(im, pts, GOLD_HI, GOLD, edge=0)
    # 투구 몸통
    side = curve((512, 236), (330, 300), (286, 560))
    fill(im, side + mirror(side)[::-1], STEEL_HI, STEEL_LO)
    d = ImageDraw.Draw(im)
    for x in (400, 624):
        d.line(curve((512, 250), (x, 330), (x - (20 if x < 512 else -20), 545)), fill=STEEL_LO + (255,), width=12)
    fill(im, [(484, 214), (540, 214), (552, 560), (472, 560)], GOLD_HI, GOLD_LO, edge=10)
    # 이마 테와 챙
    fill(im, [(262, 530), (762, 530), (800, 622), (512, 590), (224, 622)], GOLD_HI, GOLD_LO)
    fill(im, circle(512, 556, 40), RED_HI, RED_LO, edge=10)
    return shadowed(plate((58, 74, 104), (22, 26, 42)), im)


def banner():
    """바람에 날리는 붉은 군기와 창끝."""
    im, _ = layer()
    fill(im, [(286, 250), (322, 250), (322, 930), (286, 930)], (150, 100, 56), (84, 52, 30), edge=12)
    top = curve((322, 300), (480, 210), (620, 310)) + curve((620, 310), (740, 390), (880, 300))
    tail = [(790, 470), (872, 640)]
    bottom = curve((872, 640), (740, 720), (610, 640)) + curve((610, 640), (470, 550), (322, 650))
    fill(im, top + tail + bottom, RED_HI, RED_LO)
    fill(im, circle(560, 474, 104), GOLD_HI, GOLD_LO, edge=12)
    # 산성 문루 문장
    fill(im, [(486, 470), (512, 424), (608, 424), (634, 470)], RED_LO, INK, edge=0)
    fill(im, [(504, 470), (616, 470), (616, 530), (582, 530), (582, 492), (538, 492), (538, 530), (504, 530)], RED_LO, INK, edge=0)
    spear = [(304, 96), (352, 190), (324, 262), (284, 262), (256, 190)]
    fill(im, spear, STEEL_HI, STEEL_LO)
    fill(im, [(262, 256), (346, 256), (336, 296), (272, 296)], GOLD_HI, GOLD_LO, edge=10)
    return shadowed(plate((86, 104, 92), (28, 38, 40)), im)


def crest():
    """둥근 방패 위로 엇갈린 창 두 자루 (게임 안 병영 아이콘과 같은 문장)."""
    im, _ = layer()
    def bar(a, b, w):
        dx, dy = b[0] - a[0], b[1] - a[1]
        l = math.hypot(dx, dy); nx, ny = -dy / l * w / 2, dx / l * w / 2
        return [(a[0] + nx, a[1] + ny), (b[0] + nx, b[1] + ny), (b[0] - nx, b[1] - ny), (a[0] - nx, a[1] - ny)]
    shaft, tip = bar((226, 876), (744, 262), 40), [(872, 110), (816, 268), (767, 281), (721, 243), (727, 192)]
    for f in (lambda p: p, mirror):
        fill(im, f(shaft), (176, 118, 66), (98, 60, 34), edge=12)
    for f in (lambda p: p, mirror):
        fill(im, f(tip), STEEL_HI, STEEL_LO, edge=12)
    fill(im, circle(512, 540, 262), GOLD_HI, GOLD_LO)
    fill(im, circle(512, 540, 218), BLUE_HI, BLUE_LO, edge=10)
    for k in range(8):
        a = math.pi / 4 * k + math.pi / 8
        fill(im, circle(512 + 240 * math.cos(a), 540 + 240 * math.sin(a), 13, 20), INK, INK, edge=0)
    petals = []
    for k in range(48):   # 여덟 잎 꽃무늬
        a = 2 * math.pi * k / 48
        r = 112 + 46 * math.cos(8 * a)
        petals.append((512 + r * math.cos(a), 540 + r * math.sin(a)))
    fill(im, petals, GOLD_HI, GOLD, edge=8)
    fill(im, circle(512, 540, 58), RED_HI, RED_LO, edge=10)
    return shadowed(plate((120, 50, 40), (48, 18, 22)), im)


def main():
    out = sys.argv[1]
    os.makedirs(out, exist_ok=True)
    icons = {"a_helmet": helmet(), "b_banner": banner(), "c_crest": crest()}
    sheet = Image.new("RGB", (1500, 700), (44, 46, 52))
    for i, (name, im) in enumerate(icons.items()):
        size = lambda s: im.resize((s, s), Image.LANCZOS)
        size(512).save(os.path.join(out, f"icon_{name}_512.png"))
        size(256).save(os.path.join(out, f"icon_{name}_256.png"))
        im.resize((256, 256), Image.LANCZOS).save(os.path.join(out, f"icon_{name}.ico"), sizes=[(s, s) for s in (16, 24, 32, 48, 64, 128, 256)])
        jpg = Image.new("RGB", (N, N), (22, 22, 28))   # JPG 는 투명이 없어 모서리를 어두운 색으로
        jpg.paste(im, (0, 0), im)
        jpg.resize((184, 184), Image.LANCZOS).save(os.path.join(out, f"icon_{name}_184.jpg"), quality=95)
        x = 20 + i * 500
        big = size(440)
        sheet.paste(big, (x, 20), big)
        px = x
        for s in (128, 64, 48, 32, 16):
            small = size(s)
            sheet.paste(small, (px, 500), small)
            px += s + 24
    sheet.save(os.path.join(out, "icon_sheet.png"))


if __name__ == "__main__":
    main()
