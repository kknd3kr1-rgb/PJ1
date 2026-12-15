using UnityEditor;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 지형 무늬 그림(Presentation/Resources/PJ1)은 색이 아니라 "0.5 = 변화 없음" 인 배율 값이라 선형(sRGB 끔)으로 가져온다.
    /// 밉맵·반복·압축은 켠다 (줌아웃 때 반짝임 방지, 그래픽 메모리 절약).
    /// </summary>
    public class PresentationTextureImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Assets/PJ1/Presentation/Resources/PJ1/terrain_")) return;
            var importer = (TextureImporter)assetImporter;
            importer.sRGBTexture = false;
            importer.mipmapEnabled = true;
            importer.wrapMode = UnityEngine.TextureWrapMode.Repeat;
            importer.filterMode = UnityEngine.FilterMode.Trilinear;
            importer.textureCompression = TextureImporterCompression.Compressed;
        }
    }
}
