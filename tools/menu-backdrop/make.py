"""첫 화면 배경 그림: 스토어 촬영 도구(Editor/StoreShots.cs)가 찍은 실제 게임 화면을 메뉴가 잘 읽히게 어둡고 흐리게 만든다.
실행: python -I tools/menu-backdrop/make.py unity/Logs/StoreShots/all_1_base.png 결과.jpg
· 왼쪽(제목·버튼 자리)과 아래쪽(행군하는 병사 줄 자리)은 더 어둡고 흐리게, 오른쪽 위의 본진은 또렷하게 남긴다.
· 저녁 빛으로 색을 맞춘다. 글자는 넣지 않는다."""
import sys
import numpy as np
from PIL import Image, ImageFilter

src, out = sys.argv[1:3]
im = Image.open(src).convert('RGB').resize((1920, 1080), Image.LANCZOS)
sharp = np.asarray(im, np.float32) / 255
soft = np.asarray(im.filter(ImageFilter.GaussianBlur(7)), np.float32) / 255
h, w = sharp.shape[:2]
u, v = np.meshgrid(np.linspace(0, 1, w), np.linspace(0, 1, h))   # v 는 위에서 아래로


def ramp(x, a, b):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


left = 1 - ramp(u, 0.12, 0.5)
low = ramp(v, 0.52, 0.85)
edge = ramp(np.hypot((u - 0.6) * 1.1, v - 0.4), 0.35, 0.8)
blur = np.clip(np.maximum(np.maximum(left, low), edge * 0.7), 0, 1)[..., None]
c = sharp * (1 - blur) + soft * blur
gray = c @ np.array([0.3, 0.59, 0.11], np.float32)
c = gray[..., None] * 0.25 + c * 0.75                              # 초록을 조금 눌러 차분하게
c = c * np.array([1.06, 0.94, 0.80], np.float32)                   # 저녁 빛
light = 0.78 * (1 - 0.5 * left) * (1 - 0.4 * low) * (1 - 0.45 * edge)
c = c * light[..., None] + np.array([0.012, 0.014, 0.024], np.float32)
c += np.random.default_rng(1).normal(0, 0.004, (h, w, 1))          # 어두운 곳의 색 띠 방지
Image.fromarray((np.clip(c, 0, 1) * 255 + 0.5).astype(np.uint8)).save(out, quality=88, subsampling=0)
