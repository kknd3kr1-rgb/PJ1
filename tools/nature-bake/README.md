# 자연 모델 굽기 (nature.bytes)

`unity/Assets/PJ1/Presentation/Resources/PJ1/nature.bytes` 를 만드는 도구. 게임은 이 파일만 읽는다 (원본 모델은 저장소에 넣지 않는다). 읽기 코드는 Presentation/NatureModels.cs, 쓰는 곳은 ForestRenderer.

**두 단계**: bake.py 가 전체 모델(AO 포함, 약 3.3MB)을 `unity/Logs/NatureBake/nature_full.bytes` 로 굽고, lod.py 가 숲에 쓸 7개(활엽 CommonTree_1·2·5, 소나무 Pine_1·2·5, 덤불 Bush_Common_Flowers)만 골라 삼각형을 줄인 LOD0(약 750, 덤불 400)·LOD1(약 200, 덤불 120) 판 `이름@0`·`이름@1` 14개를 게임용 nature.bytes 로 쓴다 (AO 를 다시 굽지 않음, 약 12초).
```
python -I lod.py <nature_full.bytes> <게임용 nature.bytes>
```

## 지형 소품 (R8, props.bytes)
bake.py 에 `--models A,B,...` 를 주면 고른 모델만 굽는다. 소품 원본을 구운 뒤 props.py 가 LOD0(줌인)·LOD1(기본 줌, 큰 소품만) 판을 `Resources/PJ1/props.bytes` 로 쓴다 (형식 PJN1 그대로, 읽기 PropRenderer → NatureModels.Read). 모델 목록·삼각형 목표는 props.py 의 PROPS, 순서·이름은 PropRenderer.Kinds 와 맞춘다.
```
python -I bake.py <원본 glTF 폴더> ../../unity/Logs/PropBake/props_full.bytes ../../unity/Logs/PropBake/props_full.txt --models Rock_Medium_1,Rock_Medium_2,Rock_Medium_3,Pebble_Round_1,Pebble_Round_3,Pebble_Square_4,Bush_Common,Bush_Common_Flowers,Grass_Common_Tall,Grass_Common_Short,Grass_Wispy_Tall,Fern_1,Plant_1_Big,Flower_3_Group,Flower_4_Group
python -I props.py ../../unity/Logs/PropBake/props_full.bytes ../../unity/Assets/PJ1/Presentation/Resources/PJ1/props.bytes
```

## 원본
Quaternius **Stylized Nature MegaKit** (CC0, 출처는 docs/asset-credits.md). `glTF/*.gltf` + `.bin` + 텍스처 png 가 한 폴더에 있어야 한다 (예: `C:\Users\user\Desktop\PJ1-assets-raw\nature\glTF`). 원본은 읽기만 한다.

## 실행
```
python -I bake.py <원본 glTF 폴더> <출력 nature.bytes> [models.txt] [--rays 16]   # 약 5~8분 (numpy, 광선 검사)
python -I preview.py <nature.bytes> <그림.png>                                    # 정점 색×AO 만으로 35° 내려다본 접촉 시트
```
필요: Python 3, numpy, Pillow. `../unit-bake/` 의 gltf.py(glTF 읽기)·preview.py(렌더러)를 가져다 쓴다.
굽는 모델 목록은 bake.py 의 `MODELS`. 결과 요약(모델별 정점·삼각형·키·크기·AO)은 `models.txt`.

## 굽는 방법
- 색: 기본색 텍스처를 32×32 알파 가중 평균으로 줄여 꼭짓점 UV 로 양선형 샘플 (sRGB 그대로). 잎 카드는 꼭짓점이 UV 모서리(투명)에 있어서 불투명 비율이 낮은 칸은 텍스처 전체 불투명 평균색으로 대체한다.
- AO: 꼭짓점 법선 반구에서 코사인 가중 광선 16개, 자기 메시 삼각형(광선 길이 = 키의 30%)에 맞으면 가림. 0=어두움 1=열림.
- 바운드: 노드 변환을 적용한 뒤 모델의 최소·최대 (m, 원본 단위). 키 정규화는 `hi.y - lo.y` 로.
- 좌표는 glTF 그대로 (Y 위, 오른손 좌표). 유니티(왼손)로 읽을 때 x 를 뒤집고 삼각형 순서를 바꿔야 한다.

## 바이너리 형식 (little-endian, units.bytes 와 같은 스타일)
```
"PJN1" (4바이트)
int32 version(=1), int32 모델 수
모델마다:
  string 이름        (uint16 바이트 길이 + UTF-8)
  float32 × 6        minX minY minZ maxX maxY maxZ
  int32 서브메시 수 S
  S × { int32 마스크(1=알파 컷 재질: 잎·줄기 등, 0=불투명), int32 인덱스 시작, int32 인덱스 개수 }
  int32 정점 수 V, int32 인덱스 수 I
  float32 × 3V 위치,  float32 × 3V 법선,
  uint8 × 4V   R G B AO  (색은 sRGB 0~255, AO 0~255)
  int32 × I    삼각형 인덱스 (모델 전체 기준, 서브메시 순서대로)
```

## 알려진 한계
- 알파 컷은 텍스처 없이 표현할 수 없다. 활엽수·덤불·풀 카드는 투명 가장자리 없이 카드 모양 그대로 나온다 (모양이 뾰족한 카드 뭉치로 보임). 필요하면 R4 에서 마스크 서브메시에 간단한 잎 모양 알파 텍스처 하나를 쓰거나 카드를 줄인다.
- 삼각형 수가 큼: 활엽수 3,200~6,300, 소나무 1,600~5,000, 뒤틀린 나무 약 9,000. 숲에는 LOD(삼각형 줄이기, tools/unit-bake/simplify.py)나 인스턴싱 + 거리 컬링이 필요.

## 라이선스
CC0 (Quaternius). docs/asset-credits.md 에 기록되어 있다.
