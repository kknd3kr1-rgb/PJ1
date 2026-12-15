# 외부 그림 출처·라이선스

Steam 출시 전에 이 목록의 라이선스를 다시 확인한다. 새 외부 파일을 넣으면 여기에 적는다.

| 게임 파일 | 원본 | 작가 | 라이선스 | 받은 날 | 가공 |
|---|---|---|---|---|---|
| unity/Assets/PJ1/Presentation/Resources/PJ1/terrain_grass.png | "Tileable Grass Textures - Set 1" 의 Grass_01.png (512×512) — https://opengameart.org/content/tileable-grass-textures-set-1 | Cethiel | CC0 | 2026-12-14 | 채도 50%, 평균색으로 나눠 0.5 = 변화 없음인 무늬로 변환 |
| unity/Assets/PJ1/Presentation/Resources/PJ1/terrain_detail.png (R 채널) | "4 hand painted ground textures" 의 dirt_9.png (512×512) — https://opengameart.org/content/4-hand-painted-ground-textures | drummyfish | CC0 | 2026-12-14 | 밝기만, 대비 80%, 0.5 = 변화 없음 |
| unity/Assets/PJ1/Presentation/Resources/PJ1/terrain_detail.png (G 채널) | 같은 묶음의 pavement_1.png (512×512) | drummyfish | CC0 | 2026-12-14 | 밝기만, 0.5 = 변화 없음 |

## 가져오기·내보내기
- 두 그림은 `.import` 설정(VRAM 압축 + 밉맵)으로 가져온 텍스처를 `GD.Load` 로 쓴다. 내보낸 게임에도 압축본이 들어간다.
- 가져오기 전(에디터를 열거나 `--headless --import` 를 하기 전)에는 PNG 를 직접 읽고 "[지형] 가져오기 전 그림을 직접 읽음" 을 출력한다.
