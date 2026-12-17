# 외부 그림·자료 출처·라이선스

Steam 출시 전에 이 목록의 라이선스를 다시 확인한다. 새 외부 파일을 넣으면 여기에 적는다.

| 게임 파일 | 원본 | 작가 | 라이선스 | 받은 날 | 가공 |
|---|---|---|---|---|---|
| unity/Assets/PJ1/Presentation/Resources/PJ1/terrain_grass.png | "Tileable Grass Textures - Set 1" 의 Grass_01.png (512×512) — https://opengameart.org/content/tileable-grass-textures-set-1 | Cethiel | CC0 | 2026-12-14 | 채도 50%, 평균색으로 나눠 0.5 = 변화 없음인 무늬로 변환 |
| unity/Assets/PJ1/Presentation/Resources/PJ1/terrain_detail.png (R 채널) | "4 hand painted ground textures" 의 dirt_9.png (512×512) — https://opengameart.org/content/4-hand-painted-ground-textures | drummyfish | CC0 | 2026-12-14 | 밝기만, 대비 80%, 0.5 = 변화 없음 |
| unity/Assets/PJ1/Presentation/Resources/PJ1/terrain_detail.png (G 채널) | 같은 묶음의 pavement_1.png (512×512) | drummyfish | CC0 | 2026-12-14 | 밝기만, 0.5 = 변화 없음 |
| unity/Assets/StreamingAssets/Terrain/yangpyeong_600.hgt | AWS Open Data "Terrain Tiles" (Mapzen, skadi 형식) N37E127.hgt — https://s3.amazonaws.com/elevation-tiles-prod/skadi/N37/N37E127.hgt.gz , 원자료 SRTM 1초(약 30m) | NASA/USGS SRTM (Mapzen 가공) | SRTM 은 퍼블릭 도메인, Terrain Tiles 는 출처 표기 조건 (https://github.com/tilezen/joerd/blob/master/docs/attribution.md) — 출시 전 크레딧에 표기 | 2026-12-16 | 3601² 중 x 1500~2099, y 1500~2099 (북위 약 37.42~37.58, 동경 약 127.42~127.58, 양평·가평 남쪽) 600×600 칸만 잘라 같은 hgt 형식으로 저장 |
| unity/Assets/PJ1/Presentation/Resources/PJ1/units.bytes (사람 몸·머리·팔다리·투구·망토·검·도끼·단검·활·석궁·화살통·방패) | "KayKit - Character Pack: Adventurers" Free 2.0 (KayKit_Adventurers_2.0_FREE.zip, 12MB) — https://kaylousberg.itch.io/kaykit-adventurers | Kay Lousberg (www.kaylousberg.com) | CC0 (묶음 안 License.txt, 출처 표기는 선택) | 2026-12-17 | tools/unit-bake 로 glTF 를 읽어 크기 0.78배, 텍스처 대신 정점 색, 강조색·망토는 팀 색 표시, QEM 으로 LOD 2단계 추가 |
| 같은 파일 (사람 동작: 서기·걷기·달리기·공격·활·석궁·앉기) | "KayKit - Character Animations" Free 1.1 (14MB) — https://kaylousberg.itch.io/kaykit-character-animations | Kay Lousberg | CC0 | 2026-12-17 | Rig_Medium 동작을 24fps 뼈 행렬 텍스처로 구움 (말 탄 사람은 앉기 아랫몸 + 동작 윗몸) |
| 같은 파일 (말) | Quaternius "Horse" (glb, 1.1MB) — https://poly.pizza/m/qvTrSG9pZF | Quaternius | CC0 (Public Domain) | 2026-12-17 | 옆으로 1.5배 통통하게, 털색 4가지(갈색·검정·흰색·누런색)로 바꿔 칠함, Idle·Walk·Gallop 동작을 구움 |

## 가져오기·내보내기
- 두 그림은 `.import` 설정(VRAM 압축 + 밉맵)으로 가져온 텍스처를 `GD.Load` 로 쓴다. 내보낸 게임에도 압축본이 들어간다.
- 가져오기 전(에디터를 열거나 `--headless --import` 를 하기 전)에는 PNG 를 직접 읽고 "[지형] 가져오기 전 그림을 직접 읽음" 을 출력한다.
