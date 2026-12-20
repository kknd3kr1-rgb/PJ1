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
python -I preview.py <units.bytes> <그림.png> [mounted]            # 유니티 없이 자세·말·LOD 확인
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
