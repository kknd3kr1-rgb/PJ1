using PJ1.Simulation;

namespace PJ1.Presentation
{
    /// <summary>효과 그림 묶음 종류 (Resources/PJ1/Fx/fx-이름.png, 표는 fx.txt).</summary>
    public enum FxKind : byte { Sword, Spear, Hit, Heavy, Wood, Stone, Build, Hoof, Collapse, Fall, Done }

    /// <summary>
    /// 어떤 일에 어떤 효과를 쓸지 (사용자 요청 2026-12-19 "병종 확인하고 한번에 적용", 절제판 — 삼국지 시대 냉병기, 마법 없음).
    /// 무기가 같은 병종은 같은 효과: 칼(검병·단검병·기병(검)·정찰병·기병 정찰대) 궤적, 창(창병·창기병) 선,
    /// 망치병·중갑기병·창기병은 맞은 자리 흙먼지가 크고(Heavy), 그 밖(활·석궁·모름)은 작은 흙먼지·핏방울(Hit). 건물이 맞으면 나무 부스러기.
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
            if (attackerType == UnitCatalog.Dagger.Id) return 0.75f;
            if (attackerType == UnitCatalog.Lancer.Id || attackerType == UnitCatalog.HeavyCavalry.Id) return 1.2f;
            return 1f;
        }

        // 큰 전투에서 읽히게 (2026-12-27): 가까이서는 휘두름 궤적, 멀리서는 싸우는 줄을 따라 옅은 흙먼지.
        /// <summary>1m 가 이보다 적은 픽셀로 보이면 멀리로 본다 (1080p 기본 줌 13.5).</summary>
        public const float FarPixels = 20f;
        /// <summary>같은 자리(<see cref="ThrottleCell"/> m 칸)에서 휘두름·맞음 효과를 다시 띄우기까지 (초). 수천 기가 싸워도 싸움터 전체에 고르게 나고 겹겹이 쌓이지 않는다.</summary>
        public const float ThrottleCell = 2.5f, SwingGap = 0.22f, HitGap = 0.1f, FarHitGap = 0.2f;
        /// <summary>멀리서 먼지를 키우는 배율 (맞음·발굽).</summary>
        public const float FarHitScale = 1.6f, FarHoofScale = 1.35f;
        /// <summary>전투 효과가 입자 자리를 다 채워 건물 무너짐·투석 착탄이 빠지지 않게 남겨 두는 알 수.</summary>
        public const int ReservedParticles = 600;

        /// <summary>땅 1m 의 화면 픽셀 수 (UnitRenderer 의 LOD 기준과 같은 셈).</summary>
        public static float PixelsPerMeter(UnityEngine.Camera cam) => cam.pixelHeight / (2f * UnityEngine.Mathf.Max(0.01f, cam.orthographicSize));

        /// <summary>자리가 남을 때만 띄우는 흔한 효과인지.</summary>
        public static bool Common(FxKind kind) => kind is FxKind.Sword or FxKind.Spear or FxKind.Hit or FxKind.Heavy or FxKind.Hoof or FxKind.Wood or FxKind.Fall;

        /// <summary>자리를 나누는 칸 번호 (64×64 칸 = 160m 마다 되풀이, 기본 화면 너비 142m 보다 넓다).</summary>
        public static int ThrottleIndex(Unity.Mathematics.float2 at)
        {
            var c = (Unity.Mathematics.int2)Unity.Mathematics.math.floor(at / ThrottleCell) & 63;
            return c.y * 64 + c.x;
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
