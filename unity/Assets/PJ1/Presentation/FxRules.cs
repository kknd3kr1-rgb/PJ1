using PJ1.Simulation;

namespace PJ1.Presentation
{
    /// <summary>효과 그림 묶음 종류 (Resources/PJ1/Fx/fx-이름.png, 표는 fx.txt).</summary>
    public enum FxKind : byte { Sword, Spear, Hit, Heavy, Wood, Stone, Build, Hoof, Collapse, Fall, Done }

    /// <summary>
    /// 어떤 일에 어떤 효과를 쓸지 (사용자 요청 2026-12-19 "병종 확인하고 한번에 적용", 절제판 — 삼국지 시대 냉병기, 마법 없음).
    /// 무기가 같은 병종은 같은 효과: 칼(검병·단검병·기병(검)·정찰병·기병 정찰대) 궤적, 창(창병·창기병) 선,
    /// 망치병·중갑기병·창기병은 맞은 자리 흙먼지가 크고(Heavy), 그 밖(활·석궁·일꾼·모름)은 작은 흙먼지·핏방울(Hit). 건물이 맞으면 나무 부스러기.
    /// </summary>
    public static class FxRules
    {
        /// <summary>때린 유닛 자리에 그릴 휘두름 효과 (없으면 null). attackerType = 병종 번호, 모르면 -1.</summary>
        public static FxKind? Swing(int attackerType)
        {
            if (attackerType == UnitCatalog.Swordsman.Id || attackerType == UnitCatalog.Dagger.Id || attackerType == UnitCatalog.SwordCavalry.Id
                || attackerType == UnitCatalog.Scout.Id || attackerType == UnitCatalog.ScoutCavalry.Id) return FxKind.Sword;
            if (attackerType == UnitCatalog.Spearman.Id || attackerType == UnitCatalog.Lancer.Id) return FxKind.Spear;
            return null;
        }

        /// <summary>맞은 자리에 그릴 효과.</summary>
        public static FxKind Impact(int attackerType, bool targetIsBuilding)
        {
            if (targetIsBuilding) return FxKind.Wood;
            if (attackerType == UnitCatalog.Hammerman.Id || attackerType == UnitCatalog.HeavyCavalry.Id || attackerType == UnitCatalog.Lancer.Id) return FxKind.Heavy;
            return FxKind.Hit;
        }

        /// <summary>효과 크기 배율 (단검은 작게, 기병 돌격은 크게).</summary>
        public static float Scale(int attackerType)
        {
            if (attackerType == UnitCatalog.Dagger.Id || attackerType == UnitCatalog.Worker.Id) return 0.75f;
            if (attackerType == UnitCatalog.Lancer.Id || attackerType == UnitCatalog.HeavyCavalry.Id) return 1.2f;
            return 1f;
        }

        /// <summary>쓰러진 자리 흙먼지 크기 (말 탄 병종은 크게, 모르면 보통).</summary>
        public static float FallScale(int typeId)
            => typeId >= 0 && typeId < UnitCatalog.All.Count && UnitCatalog.All[typeId].Stats.Mounted ? 1.4f : 1f;

        /// <summary>걸어서 움직이는 병사가 발밑 먼지를 낼 속도 (m/초). 말은 <see cref="HoofSpeed"/>.</summary>
        public const float MarchSpeed = 3f, HoofSpeed = 4f;

        /// <summary>캐는 자원의 부스러기.</summary>
        public static FxKind Chips(ResourceKind kind) => kind == ResourceKind.Stone ? FxKind.Stone : FxKind.Wood;
    }
}
