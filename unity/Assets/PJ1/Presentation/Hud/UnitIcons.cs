using System.Collections.Generic;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 병종 아이콘 (graphics-plan 5단계, 2026-12-17): 실제 3D 유닛 모델을 내 스킨·내 팀 색으로 작게 그려 둔다 (병종마다 처음 요청할 때 한 번).
    /// 그림 파일이 없어 스킨을 바꾸면 아이콘도 같은 모습이다. 게임 중 안개 전역값을 잠시 비우고 그린 뒤 되돌린다.
    /// </summary>
    public static class UnitIcons
    {
        public const int Size = 96;
        private static readonly Dictionary<int, Texture2D> _cache = new();
        private static UnitPortrait _portrait;
        private static readonly List<(Mesh, InstanceData[])> _batches = new();

        public static Texture2D For(UnitType type)
        {
            if (_cache.TryGetValue(type.Id, out var tex) && tex != null) return tex;
            return _cache[type.Id] = Draw(type);
        }

        /// <summary>그려 둔 아이콘을 버린다 (팀 색이 바뀌었을 때). 다음에 쓸 때 다시 그린다.</summary>
        public static void Clear()
        {
            foreach (var t in _cache.Values)
                if (t != null) Destroy(t);
            _cache.Clear();
        }

        private static Texture2D Draw(UnitType type)
        {
            _portrait ??= new UnitPortrait(Size, Size);
            var skins = SkinSettings.Player;
            var skin = type.Id < skins.Length ? skins[type.Id] : default;
            var mesh = UnitMeshes.Build(type, skin);
            bool mounted = type.Stats.Mounted;
            // 오른쪽 앞을 비스듬히 보게 (무기·방패가 보이게)
            var inst = UnitPortrait.Instance(Vector3.zero, -0.6f, 0);

            var fog = Shader.GetGlobalTexture("_PJ1FogTex");
            var half = Shader.GetGlobalVector("_PJ1MapHalf");
            UnitPortrait.ClearFog();
            _batches.Clear();
            _batches.Add((mesh, new[] { inst }));
            _portrait.Render(_batches, new Vector3(0, mounted ? 0.8f : 0.55f, mounted ? 0.2f : 0f), mounted ? 1.45f : 0.95f, 0f, new Color(0, 0, 0, 0), 22f);
            if (fog != null) Shader.SetGlobalTexture("_PJ1FogTex", fog);
            Shader.SetGlobalVector("_PJ1MapHalf", half);

            var prev = RenderTexture.active;
            RenderTexture.active = _portrait.Texture;
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { name = $"PJ1 Unit Icon {type.Key}", filterMode = FilterMode.Bilinear };
            tex.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
            tex.Apply(false, false);
            RenderTexture.active = prev;
            Destroy(mesh);
            return tex;
        }

        private static void Destroy(Object o)
        {
            if (Application.isPlaying) Object.Destroy(o);
            else Object.DestroyImmediate(o);
        }
    }
}
