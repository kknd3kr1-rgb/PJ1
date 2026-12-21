using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 지형 재질 배열 (R5 지형 스플랫, docs/graphics-rebuild.md 5장 1번).
    /// Resources/PJ1/terrain_mats.bytes = tools/terrain-tex/bake.py 가 구운 PNG 한 장(정사각 층을 세로로 이어 붙임, 층 0 이 맨 아래).
    /// 층마다 RGB = 0.5 × 무늬(색표 색에 ×2 해 곱함), A = 높이(높이 섞기 경계).
    /// 층 순서: 0 풀(기본) · 1 풀(덩어리 얼룩, 큰 무늬로도 씀) · 2 흙 · 3 바위 · 4 밝은 바위.
    /// </summary>
    public static class TerrainMaterials
    {
        public const int LayerCount = 5;
        private static Texture2DArray _shared;

        /// <summary>한 번 만들어 두고 함께 쓴다. 파일이 없거나 깨졌으면 회색 1픽셀 층(무늬 없음)으로 대신한다.</summary>
        public static Texture2DArray Shared => _shared != null ? _shared : (_shared = Load());

        private static Texture2DArray Load()
        {
            var asset = Resources.Load<TextAsset>("PJ1/terrain_mats");
            var png = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                if (asset != null && png.LoadImage(asset.bytes, false)
                    && png.width > 0 && png.height == png.width * LayerCount)
                {
                    int size = png.width;
                    var all = png.GetPixels32();
                    var arr = new Texture2DArray(size, size, LayerCount, TextureFormat.RGBA32, true, true)
                    {
                        name = "PJ1 TerrainMats",
                        wrapMode = TextureWrapMode.Repeat,
                        filterMode = FilterMode.Trilinear,
                        anisoLevel = 4,
                    };
                    var layer = new Color32[size * size];
                    for (int i = 0; i < LayerCount; i++)
                    {
                        System.Array.Copy(all, i * size * size, layer, 0, size * size);
                        arr.SetPixels32(layer, i, 0);
                    }
                    arr.Apply(true, true);   // 밉맵 만들고 CPU 사본은 버린다
                    Debug.Log($"[지형 재질] {size}×{size} × {LayerCount}층 읽음");
                    return arr;
                }
                Debug.LogWarning("[지형 재질] terrain_mats 가 없거나 크기가 맞지 않아 무늬 없이 그린다");
            }
            finally
            {
                if (Application.isPlaying) Object.Destroy(png); else Object.DestroyImmediate(png);   // EditMode 테스트·SceneShots 에서도 불림
            }

            var flat = new Texture2DArray(1, 1, LayerCount, TextureFormat.RGBA32, false, true) { name = "PJ1 TerrainMats (빈)" };
            var gray = new[] { new Color32(128, 128, 128, 128) };
            for (int i = 0; i < LayerCount; i++) flat.SetPixels32(gray, i, 0);
            flat.Apply(false, true);
            return flat;
        }
    }
}
