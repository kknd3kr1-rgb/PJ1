using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 메뉴 배경 그림을 코드로 그린다 (그림 파일 없음): 해 질 녘 하늘, 겹겹의 먼 산, 둥근 숲 띠, 얼룩진 앞 들판.
    /// 게임 지형과 같은 회화풍 색을 쓰되 특정 게임 그림을 따르지 않는 흔한 풍경 구성이다.
    /// </summary>
    public static class MenuBackdrop
    {
        public static Texture2D Make(int w, int h, int seed)
        {
            var px = new Color[w * h];
            float so = seed % 1000 * 0.37f;
            Color skyTop = new(0.13f, 0.17f, 0.27f), skyMid = new(0.45f, 0.42f, 0.48f), horizon = new(0.93f, 0.7f, 0.45f);
            // 먼 산 → 가까운 언덕 (y 는 아래에서 위로 0~1)
            var layers = new (float Base, float Amp, float Freq, Color Col)[]
            {
                (0.52f, 0.1f, 2.2f, new Color(0.42f, 0.44f, 0.52f)),
                (0.45f, 0.08f, 3.5f, new Color(0.3f, 0.36f, 0.38f)),
                (0.36f, 0.05f, 9f, new Color(0.17f, 0.25f, 0.17f)),   // 숲 띠 (둥근 나무 윤곽)
                (0.27f, 0.03f, 2.5f, new Color(0.3f, 0.4f, 0.21f)),   // 앞 들판
            };
            for (int y = 0; y < h; y++)
            {
                float v = y / (float)(h - 1);
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)(w - 1);
                    // 하늘: 위는 어둡고 지평선 쪽은 노을, 옅은 구름 얼룩
                    Color c = v > 0.62f ? Color.Lerp(skyMid, skyTop, (v - 0.62f) / 0.38f) : Color.Lerp(horizon, skyMid, Mathf.Clamp01((v - 0.35f) / 0.27f));
                    float cloud = Mathf.PerlinNoise(u * 3f + so, v * 9f + so) * Mathf.PerlinNoise(u * 7f + 3f, v * 20f + so);
                    c = Color.Lerp(c, new Color(0.98f, 0.82f, 0.7f), Mathf.Clamp01(cloud - 0.25f) * 0.5f * Mathf.Clamp01((v - 0.45f) * 3f));
                    for (int l = 0; l < layers.Length; l++)
                    {
                        var L = layers[l];
                        float ridge = L.Base + L.Amp * (Mathf.PerlinNoise(u * L.Freq + so + l * 11f, l * 3.1f) - 0.5f) * 2f;
                        if (l == 2) ridge += 0.025f * Mathf.Abs(Mathf.Sin(u * 140f + Mathf.PerlinNoise(u * 20f, 1f) * 6f));   // 나무 꼭대기 물결
                        if (v > ridge) continue;
                        // 아래로 갈수록 조금 진하게, 얼룩 잡음
                        float depth = Mathf.Clamp01((ridge - v) * 4f);
                        float n = Mathf.PerlinNoise(u * 40f + l * 5f, v * 40f) * 0.5f + Mathf.PerlinNoise(u * 120f, v * 120f + l) * 0.5f;
                        c = L.Col * (1f - depth * 0.18f) * (0.86f + n * 0.28f);
                        if (l == 3)
                        {
                            float dirt = Mathf.PerlinNoise(u * 6f + so, v * 14f);
                            if (dirt > 0.62f) c = Color.Lerp(c, new Color(0.47f, 0.38f, 0.25f), (dirt - 0.62f) * 2.2f);
                        }
                        // 앞쪽 레이어에 안개처럼 노을빛을 조금 섞는다 (먼 것일수록 많이)
                        c = Color.Lerp(c, horizon, (layers.Length - 1 - l) * 0.07f);
                        c.a = 1f;
                    }
                    px[y * w + x] = c;
                }
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
            tex.SetPixels(px);
            tex.Apply(false);
            return tex;
        }
    }
}
