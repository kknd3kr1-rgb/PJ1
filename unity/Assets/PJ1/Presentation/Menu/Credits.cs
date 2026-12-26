namespace PJ1.Presentation
{
    /// <summary>
    /// 만든 이·라이선스 글 (첫 화면 "만든 이", 스팀 출시 준비 2026-12-25). 내용은 docs/asset-credits.md 와 맞춘다.
    /// 꼭 보여야 하는 것: 지형 높이 자료의 출처(Terrain Tiles 조건)와 pixelfx·Steamworks.NET 의 MIT 문구 전체. CC0 는 의무가 아니지만 함께 적는다.
    /// </summary>
    public static class Credits
    {
        /// <summary>이 번호의 묶음부터 화면 오른쪽 단에 적는다.</summary>
        public const int RightColumn = 3;

        public static readonly (string Title, string Text)[] Sections =
        {
            ("사람·말 모델과 동작",
             "KayKit - Character Pack: Adventurers, KayKit - Character Animations\nKay Lousberg (www.kaylousberg.com) - CC0\n\n"
             + "Horse\nQuaternius (quaternius.com) - CC0"),
            ("숲과 지형 소품",
             "Stylized Nature MegaKit\nQuaternius (quaternius.com) - CC0"),
            ("지형 그림",
             "Hand-Painted Watercolor Terrain Textures\nJonas Voland, Voxel Core Lab GmbH - CC0\n\n"
             + "Tileable Grass Textures - Set 1\nCethiel (OpenGameArt) - CC0\n\n"
             + "4 hand painted ground textures\ndrummyfish (OpenGameArt) - CC0"),
            ("지형 높이 자료",
             "Terrain Tiles: Mapzen, AWS Open Data\nSRTM terrain data courtesy of the U.S. Geological Survey.\n(일부 지역만 잘라 게임에 맞게 고쳐 썼습니다)"),
            ("전투 효과 그림",
             "pixelfx (github.com/patch-gg/pixelfx) - MIT License (아래)\nCopyright (c) 2026 Patch\nCopyright (c) 2026 Hugo Duprez"),
            ("스팀 연결", "Steamworks.NET (github.com/rlabrecque/Steamworks.NET) - MIT License (아래)\nCopyright (c) 2013-2022 Riley Labrecque\n\nsteam_api64.dll (Steamworks SDK) (c) Valve Corporation. MIT 가 아니며 밸브 약관을 따릅니다"),
            ("MIT License", MitLicense),
            ("게임 엔진", "Unity"),
        };

        /// <summary>pixelfx 와 Steamworks.NET 이 함께 쓰는 허가 문구 (저작권 줄은 각 묶음에).</summary>
        const string MitLicense =
            "Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the \"Software\"), "
            + "to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, "
            + "and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:\n\n"
            + "The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.\n\n"
            + "THE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, "
            + "FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, "
            + "WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.";
    }
}
