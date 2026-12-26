# 유닛 3D 모델 굽기 (units.bytes)

`unity/Assets/PJ1/Presentation/Resources/PJ1/units.bytes` 를 만드는 도구. 게임은 이 파일만 읽는다 (원본 모델 파일은 저장소에 넣지 않는다).

## 원본 (모두 CC0, 출처는 docs/asset-credits.md)
`<원본 폴더>` 아래에 이렇게 풀어 둔다.
- `kaykit/x/` ← KayKit Adventurers "Free 2.0" zip (https://kaylousberg.itch.io/kaykit-adventurers)
- `kaykit_anim/x/` ← KayKit Character Animations "Free 1.1" zip (https://kaylousberg.itch.io/kaykit-character-animations)
- `horse/horse.glb` ← Quaternius "Horse" (https://poly.pizza/m/qvTrSG9pZF, glb)

itch.io 무료 묶음은 `itch.sh <게임 주소> <폴더>` 로 받을 수 있다 (`asset.zip` 이 생긴다).

## 굽기
```
python -I bake.py <이 폴더 절대 경로> <원본 폴더> <출력 units.bytes>   # 약 1분
python -I cart.py <units.bytes>                                     # 보급 수레 부품 더하기 (bake.py 다음에 꼭 돌린다)
python -I siege.py <units.bytes>                                    # 공성 병기 뼈·동작·부품 더하기 (cart.py 다음)
python -I proportion.py <units.bytes> <새 units.bytes>                # 사람 비율을 약 6등신으로 (siege.py 다음, 한 번만)
python -I preview.py <units.bytes> <그림.png> [mounted|cart|siege]       # 유니티 없이 자세·말·수레·LOD 확인
```
필요: Python 3, numpy, Pillow.

## 내용
- 사람 뼈 23개 (KayKit Rig_Medium) × 2 (서 있는 사람 / 말 탄 사람) + 말 뼈. 말 탄 사람은 아랫몸을 앉은 자세로, 윗몸을 동작 그대로 쓰고 말 등(몸통 뼈)에 붙인다.
- 동작 묶음 (24fps): idle, idle_2h, idle_bow, walk, ride(말 달리기), atk_* (무기별 공격), death, hit(맞고 움찔, Hit_A 두 배). 이름은 UnitMeshes.AttackClip/IdleClip 과 맞춘다.
- 근접 공격은 윗몸 회전을 첫 장면에서 1.2배로 키운다 (더 크게 휘두름). 판 2: 동작마다 맞는 순간(오른손이 몸 앞으로 가장 멀리 나간 장면, 0~1)을 저장해 게임이 피해 순간에 맞춘다.
- 확인: `python -I preview.py <units.bytes> <그림.png> strip atk_2h_chop hit` (동작마다 8장면, 맞는 장면 빨간 밑줄).
- 부품: 캐릭터 메시 노드 이름 그대로 (Knight_Body 등), 손에 쥐는 물건(손잡이 뼈 로컬), Horse_{bay,black,white,dun}, Saddle(팀 색).
- 텍스처 대신 정점마다 팔레트 색을 뽑아 넣는다. 캐릭터별 강조색(기사 빨강 등)과 망토는 팀 색 면으로 표시한다.
- LOD: 0 원본, 1 약 22%, 2 약 7% (QEM 줄이기).
- 보급 수레 (cart.py, 외부 에셋 없이 직접 만든 모델): Cart = 바닥·옆판·바퀴 2개·끌채·멍에, Cart_Load = 식량 자루·통·팀 색 덮개(짐이 있을 때만). 둘 다 종류 2(말 뼈), 모든 정점이 말 'Back' 뼈에 붙어 말과 함께 움직인다. 말 부품 Horse_* 와 함께 그린다. 바퀴는 뼈가 없어 돌지 않는다. 짐칸은 말 엉덩이 뒤 z -1.0 ~ -2.45, 바퀴 포함 폭 1.5. LOD 0/1/2 = 바퀴 12/8/6각, LOD2 는 짐 대신 덮개 덩어리만.
- 공성 병기 (siege.py, 직접 만든 모델): 뼈 텍스처 열 뒤에 공성 뼈 6개(Siege_Body·Axle0·Axle1·Arm·Stone·Log, 번호 = 2*NB+NH+순서)를 더한다. 다른 동작 행에서는 단위 행렬 = 쉬는 자세(투석기 팔 접힘, 돌은 밧줄 묶음 속에 숨김). 동작 siege_roll(바퀴 한 바퀴 = 2.83m), catapult_deploy(3초, 팔 감아 내리고 돌 올림), catapult_fire(맞는 순간 0.19 = 돌이 떠남, 끝은 다시 장전 자세), ram_hit(맞는 순간 0.58). 부품 Ram·Catapult (종류 2), 팀 색 = 충차 용마루 띠·깃발(지붕은 가죽색, 보급 수레와 구분), 투석기 앞 방패판·깃발.
