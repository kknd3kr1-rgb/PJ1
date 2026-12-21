# 지형 재질 배열 굽기 (R5 지형 스플랫, docs/graphics-rebuild.md 5장 1·2번)
#
# 수채 지형 텍스처(CC0, Jonas Voland / Voxel Core Lab)를 지형 셰이더용 재질 배열 한 장으로 굽는다.
# 색은 게임 색표(TerrainRenderer 색)를 그대로 쓰고, 텍스처는 "무늬"와 "높이"만 준다:
#   RGB = 0.5 × (선형 색 ÷ 층 평균색) — 셰이더에서 ×2 해 색표 색에 곱하면 평균 밝기가 그대로다
#   A   = 높이 (명도를 살짝 흐리고 2~98% 로 늘림) — 높이 섞기로 또렷하고 들쭉날쭉한 경계를 만든다
# 출력: 층을 세로로 이어 붙인 PNG 한 장(SIZE × SIZE·층 수)을 .bytes 로 저장
#       → unity/Assets/PJ1/Presentation/Resources/PJ1/terrain_mats.bytes (TerrainMaterials.cs 가 읽음)
#
# 사용: python -I tools/terrain-tex/bake.py <수채 텍스처 폴더> [출력 파일]
import sys, os
import numpy as np
from PIL import Image, ImageFilter

SIZE = 512
CONTRAST = 1.6   # 수채 텍스처는 대비가 아주 약해 무늬를 1.6배로 키운다
CHROMA = 0.2     # 색 차이는 20% 만 남긴다 (나머지는 명도 무늬)
# 셰이더 층 번호와 같은 순서 (Terrain.shader 의 LAYER_* 주석)
LAYERS = [
    ("Grass_02.png", "풀 (기본, 잔 갈라짐)"),
    ("Grass_03.png", "풀 (둥근 덩어리 얼룩) · 큰 무늬"),
    ("Dirt_03.png", "흙"),
    ("Stone_04.png", "바위"),
    ("Stone_01.png", "밝은 바위 (절벽 면)"),
]


def srgb_to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def tile_blur(img, radius):
    """가장자리가 이어지게(타일) 흐린다: 3×3 으로 붙여 흐린 뒤 가운데만 자른다."""
    w, h = img.size
    big = Image.new(img.mode, (w * 3, h * 3))
    for i in range(3):
        for j in range(3):
            big.paste(img, (i * w, j * h))
    big = big.filter(ImageFilter.GaussianBlur(radius))
    return big.crop((w, h, w * 2, h * 2))


def bake_layer(path):
    im = Image.open(path).convert("RGB").resize((SIZE, SIZE), Image.LANCZOS)
    rgb = np.asarray(im, dtype=np.float64) / 255.0
    lin = srgb_to_linear(rgb)
    mean = lin.reshape(-1, 3).mean(axis=0)
    # 명도 비율 위주: 채널별 비율만 쓰면 값이 작은 채널(풀의 파랑, 흙의 파랑)에서 무지개 얼룩이 생긴다
    lw = np.array([0.2126, 0.7152, 0.0722])
    lum_ratio = (lin @ lw) / max(float(mean @ lw), 1e-4)
    chan_ratio = lin / np.maximum(mean, 1e-4)
    ratio = lum_ratio[..., None] + (chan_ratio - lum_ratio[..., None]) * CHROMA
    ratio = 1.0 + (ratio - 1.0) * CONTRAST
    out_rgb = np.clip(ratio * 0.5, 0.0, 1.0)

    lum = Image.fromarray((np.asarray(im.convert("L"))).astype(np.uint8))
    lum = np.asarray(tile_blur(lum, 2.0), dtype=np.float64)
    lo, hi = np.percentile(lum, 2), np.percentile(lum, 98)
    height = np.clip((lum - lo) / max(hi - lo, 1e-3), 0.0, 1.0)

    out = np.dstack([out_rgb, height])
    clipped = float((ratio * 0.5 > 1.0).mean())
    return (out * 255.0 + 0.5).astype(np.uint8), mean, clipped


def main():
    if len(sys.argv) < 2:
        print(__doc__ or "사용: python -I bake.py <수채 텍스처 폴더> [출력]")
        sys.exit(1)
    src = sys.argv[1]
    here = os.path.dirname(os.path.abspath(__file__))
    default_out = os.path.join(here, "..", "..", "unity", "Assets", "PJ1", "Presentation", "Resources", "PJ1", "terrain_mats.bytes")
    dst = os.path.abspath(sys.argv[2] if len(sys.argv) > 2 else default_out)

    strip = np.zeros((SIZE * len(LAYERS), SIZE, 4), dtype=np.uint8)
    for i, (name, desc) in enumerate(LAYERS):
        data, mean, clipped = bake_layer(os.path.join(src, name))
        # 유니티 텍스처는 아래쪽이 0행이라, 층 0 이 PNG 맨 아래에 오도록 거꾸로 쌓는다 (TerrainMaterials 가 아래부터 읽음)
        row = len(LAYERS) - 1 - i
        strip[row * SIZE:(row + 1) * SIZE] = data
        print(f"층 {i} {name:14s} {desc}: 평균(선형) {mean.round(3)}, 잘린 픽셀 {clipped * 100:.2f}%")
    Image.fromarray(strip, "RGBA").save(dst, format="PNG", optimize=True)
    print(f"→ {dst} ({os.path.getsize(dst) / 1024:.0f} KB, {SIZE}×{SIZE} × {len(LAYERS)}층)")


if __name__ == "__main__":
    main()
