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
| 같은 파일 (보급 수레 Cart·Cart_Load) | 외부 에셋 없음: tools/unit-bake/cart.py 로 상자·원기둥을 직접 짜 만든 로우폴리 모델 | PJ1 (직접 제작) | — | 2026-12-23 | 말은 위 Quaternius Horse 를 그대로 씀 |
| 같은 파일 (공성 병기 Ram·Catapult 와 동작) | 외부 에셋 없음: tools/unit-bake/siege.py 로 직접 짠 로우폴리 모델·뼈 동작 | PJ1 (직접 제작) | — | 2026-12-23 | — |
| unity/Assets/PJ1/Presentation/Resources/PJ1/Fx/fx-*.png · fx.txt (칼 궤적·창 선·맞음 흙먼지·망치·부스러기·짓기 먼지·말 먼지·무너짐 연기) | pixelfx (https://github.com/patch-gg/pixelfx, 받은 판 5294518) 로 직접 쓴 효과 코드(docs/fx-src/*.js)를 --sheet 로 그림 묶음으로 뽑음. 칼 궤적·창 동작은 pixelfx 의 melee/sword-slash·melee/thrust 를 색만 바꿔 씀 | Patch, Hugo Duprez (pixelfx·Sprite Fusion 효과 코드) | MIT (출처·라이선스 문구를 함께 배포) | 2026-12-19 | 마법 느낌 빼고 절제: 쇳빛·흙빛만, 번쩍임·빛·잔상 없음. 사람 동작은 빼고 효과만 |
| unity/Assets/PJ1/Presentation/Resources/PJ1/nature.bytes (숲, R4)·props.bytes (지형 소품, R8: Rock_Medium_1~3·Bush_Common·Bush_Common_Flowers·Grass_Wispy_Tall·Plant_1_Big·Flower_3_Group·Flower_4_Group·Grass_Common_Tall·Grass_Common_Short·Fern_1·Pebble_Round_1·Pebble_Round_3·Pebble_Square_4) — 나무·덤불·풀·꽃·바위 | Quaternius "Stylized Nature MegaKit" Standard (무료판, 68종; `Stylized Nature MegaKit[Standard].zip`, 99MB) — https://quaternius.itch.io/stylized-nature-megakit . 원본 zip 은 저장소 밖 C:\Users\user\Desktop\PJ1-assets-raw | Quaternius | CC0 1.0 (묶음 안 License_Standard.txt) | 2026-12-21 | — |
| 지형 무늬·높이 (R5): Grass_02·Grass_03·Dirt_03·Stone_04·Stone_01 를 512² 로 줄여 무늬·높이만 굽고(tools/terrain-tex) `Resources/PJ1/terrain_mats.bytes` 에 넣음. 나머지 11장은 받아만 둠 — 풀·돌·물·흙 수채 텍스처 16장 1024² | Voxel Core Lab "Hand-Painted Watercolor Terrain Textures" (`VoxelCoreLab_Watercolor_Terrain_Textures_1024px.zip`, 28MB) — https://voxelcorelab.itch.io/watercolor-terrain-textures . 원본 zip 은 위와 같은 폴더 | Jonas Voland (Voxel Core Lab GmbH) | CC0 1.0 (묶음 안 LICENCE.txt, 출처 표기 선택: "Jonas Voland") | 2026-12-21 | — |

## 라이선스 다시 확인 (2026-12-25, 세션 5)
| 자료 | 결과 |
|---|---|
| KayKit Adventurers·Character Animations, Quaternius Horse·Stylized Nature MegaKit, Voxel Core Lab 수채 텍스처 | 받은 페이지에서 **CC0** 다시 확인. 상업 게임에 쓸 수 있고 출처 표기는 의무가 아님. KayKit 은 "고치지 않은 원본을 되팔지 말아 달라"는 부탁이 있음 (우리는 가공해서 게임에 넣음) |
| pixelfx (효과 그림) | **MIT**. 저작권 줄과 허가 문구 전체를 게임과 함께 배포해야 함 |
| Steamworks.NET 2025.165.0 (스팀 연결 코드, https://github.com/rlabrecque/Steamworks.NET , 커밋 ea51b029, 2026-12-26 받음, 유니티 패키지로 넣음) | **MIT**, Copyright (c) 2013-2022 Riley Labrecque. 저작권 줄과 허가 문구 전체를 게임과 함께 배포해야 함 |
| `steam_api64.dll` (위 묶음에 든 스팀 SDK 1.65 파일) | **밸브 소유, MIT 아님.** 스팀 파트너 약관을 따름 → 등록 때 배포 조건 확인. 밸브 디지털 서명 유효함을 확인 (2026-12-26) |
| Terrain Tiles (양평 높이 자료) | **출처 표기 필요**: Mapzen, "SRTM terrain data courtesy of the U.S. Geological Survey" |
| OpenGameArt 풀 무늬(terrain_grass)·땅 무늬(terrain_detail) | 두 페이지를 브라우저로 열어 **CC0** 다시 확인 (2026-12-27, 세션 7). 상업 게임에 쓸 수 있고 출처 표기는 의무가 아님. 풀 무늬: 작가 Cethiel, 따로 적은 표기 조건 없음. 땅 무늬: 작가 Drummyfish, 표기 칸에 "표기는 필요 없고, 적으려면 drummyfish 로" 라는 뜻으로 적혀 있음. 페이지에 dirt.png 로 보이는 파일의 실제 이름이 우리가 받은 dirt_9.png. "만든 이" 화면에 두 작가를 이미 적었으므로 바꿀 것 없음 |

- 게임 안 표시: 첫 화면 "만든 이" (`Presentation/Menu/Credits.cs`). 위 두 의무 항목이 빠지지 않는지 `ScreenOptionsTests` 가 확인한다. 외부 파일을 더하거나 빼면 이 문서와 `Credits.cs` 를 함께 고친다.
