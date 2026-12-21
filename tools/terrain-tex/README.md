# terrain-tex — 지형 재질 배열 굽기 (R5)

수채 지형 텍스처(CC0, Jonas Voland / Voxel Core Lab, docs/asset-credits.md)를
`unity/Assets/PJ1/Presentation/Resources/PJ1/terrain_mats.bytes` 로 굽는다.

```
python -I tools/terrain-tex/bake.py "C:/Users/user/Desktop/PJ1-assets-raw/watercolor/VoxelCoreLab_Watercolor_Terrain_Textures_1024px"
```

- 결과: 512×512 층 5개를 세로로 이어 붙인 PNG (확장자만 .bytes, 약 2.6MB). 층 0 이 맨 아래.
- 층: 0 Grass_02 풀 · 1 Grass_03 덩어리 풀(큰 무늬로도 씀) · 2 Dirt_03 흙 · 3 Stone_04 바위 · 4 Stone_01 밝은 바위(절벽 옆면).
- RGB = 0.5 × 무늬 (명도 비율 80% + 채널별 비율 20%, 대비 ×1.6). 셰이더가 ×2 해 색표 색에 곱하므로 평균 밝기·색은 색표 그대로다.
- A = 높이 (명도를 타일 흐림 2px 후 2~98% 로 늘림). 셰이더 `HBlend` 가 이 값으로 경계를 자른다.
- 읽기: `TerrainMaterials.Shared` (Texture2DArray, 밉맵·Repeat·Trilinear) → `PJ1/Terrain` 의 `_MatArr`.
- 층을 바꾸면 `LAYERS` 순서와 Terrain.shader 의 층 번호, `TerrainMaterials.LayerCount` 를 함께 고친다.
