using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 화면 쪽 셰이더·그림을 창 없이 확인한다: batchmode 에서
    /// -executeMethod PJ1.EditorTools.PresentationCheck.Run → "[화면 확인] 통과/실패" 출력 후 종료.
    /// </summary>
    public static class PresentationCheck
    {
        public static void Run()
        {
            int errors = 0;
            foreach (var name in new[] { "PJ1/Terrain", "PJ1/Instanced" })
            {
                var shader = Resources.Load<Shader>(name);
                if (shader == null) { Debug.LogError($"[화면 확인] 셰이더 없음: {name}"); errors++; continue; }
                foreach (var m in ShaderUtil.GetShaderMessages(shader))
                {
                    Debug.Log($"[화면 확인] {name}: {m.severity} {m.message} (줄 {m.line}, {m.platform})");
                    if (m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) errors++;
                }
                if (ShaderUtil.ShaderHasError(shader)) { Debug.LogError($"[화면 확인] 셰이더 오류: {name}"); errors++; }
            }
            foreach (var name in new[] { "PJ1/terrain_grass", "PJ1/terrain_detail" })
            {
                var tex = Resources.Load<Texture2D>(name);
                if (tex == null) { Debug.LogError($"[화면 확인] 그림 없음: {name}"); errors++; continue; }
                var imp = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(tex));
                Debug.Log($"[화면 확인] {name}: {tex.width}×{tex.height} {tex.format} 밉맵 {tex.mipmapCount} sRGB {imp.sRGBTexture}");
                if (imp.sRGBTexture) { Debug.LogError($"[화면 확인] {name} 은 선형(sRGB 끔)이어야 함"); errors++; }
            }
            Debug.Log(errors == 0 ? "[화면 확인] 통과" : $"[화면 확인] 실패 {errors}건");
            EditorApplication.Exit(errors == 0 ? 0 : 1);
        }
    }
}
