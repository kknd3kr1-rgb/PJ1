using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>효과 그림 묶음(Resources/PJ1/Fx/*.png, pixelfx) 가져오기 설정: 픽셀 그대로 (점 필터·압축 없음·밉맵 없음·투명).</summary>
    public sealed class FxSheetImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.Replace('\\', '/').Contains("/Resources/PJ1/Fx/")) return;
            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Default;
            ti.filterMode = FilterMode.Point;
            ti.mipmapEnabled = false;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.alphaIsTransparency = true;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.sRGBTexture = true;
        }
    }
}
