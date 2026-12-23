# 지형 소품(R8) 게임용 props.bytes 만들기: bake.py --models 로 구운 props_full.bytes 에서 소품 모델을 골라
# 삼각형을 줄인 LOD0(줌인)·LOD1(기본 줌, 큰 소품만) 판을 쓴다. 형식은 PJN1 그대로 (nature.bytes 와 같음, 읽기는 NatureModels.Read).
# 사용: python -I props.py <props_full.bytes> <출력 props.bytes>
# 출력 모델 이름 = "<원래이름>@0", 큰 소품은 "<원래이름>@1" 도. 순서·이름은 PropRenderer.Kinds 와 맞춘다.
import sys, os
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(os.path.dirname(HERE), 'unit-bake'))
from lod import read_full, write, simplify_model

# (이름, 큰 소품 여부 = 기본 줌에서도 그림, LOD0 삼각형 목표, LOD1 목표)
PROPS = [
    ('Rock_Medium_1', True, 300, 90),
    ('Rock_Medium_2', True, 240, 80),
    ('Rock_Medium_3', True, 300, 90),
    ('Bush_Common', True, 400, 120),
    ('Bush_Common_Flowers', True, 400, 120),
    ('Grass_Wispy_Tall', True, 300, 90),
    ('Plant_1_Big', True, 240, 80),
    ('Flower_3_Group', True, 300, 100),
    ('Flower_4_Group', True, 360, 120),
    ('Grass_Common_Tall', False, 200, 0),
    ('Grass_Common_Short', False, 155, 0),
    ('Fern_1', False, 200, 0),
    ('Pebble_Round_1', False, 60, 0),
    ('Pebble_Round_3', False, 60, 0),
    ('Pebble_Square_4', False, 48, 0),
]

if __name__ == '__main__':
    models = {m[0]: m for m in read_full(sys.argv[1])}
    items = []
    for nm, big, t0, t1 in PROPS:
        m = models[nm]
        for lod, tgt in (('0', t0), ('1', t1)):
            if lod == '1' and not big: continue
            d = simplify_model(m, tgt)
            items.append(('%s@%s' % (nm, lod), tuple(m[1]), d))   # 원래 바운드 유지 (LOD 끼리 키가 같아야 한다)
            print('%s@%s v=%d tri=%d' % (nm, lod, len(d['P']), len(d['F'])), flush=True)
    write(sys.argv[2], items)
    print('총 삼각형', sum(len(d['F']) for _, _, d in items), '파일', os.path.getsize(sys.argv[2]), '바이트')
