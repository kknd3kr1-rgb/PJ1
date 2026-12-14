using Godot;
using PJ1.Core;

namespace PJ1.Game;

/// <summary>
/// 병종별 자세·동작. 모션 미리보기 페이지의 "제안" 안을 그대로 옮겼다.
/// 동작 종류(대기·걷기·공격·피격·사망)와 진행 정도를 단계로 끊어 키를 만들고, 그 키의 자세를 한 번만 계산해 공유한다.
/// 공격은 공격 간격 전체를 한 주기로 보고, 실제 타격(TimeSinceAttack = 0)이 동작의 타격 순간(StrikePoint)에 오도록 맞춘다.
/// </summary>
public sealed partial class UnitView
{
    private const float UA = 0.32f, FA = 0.30f, TH = 0.48f, SH = 0.47f;   // 위팔·아래팔·허벅지·정강이
    private const float IdlePeriod = 5.2f;   // 대기 동작 한 주기 (초)
    private const float Tau = Mathf.Tau;

    private static readonly Color Steel = new(0.8f, 0.8f, 0.84f);
    private static readonly Color Wood = new(0.45f, 0.3f, 0.17f);
    private static readonly Color BowString = new(0.9f, 0.88f, 0.8f);
    private static readonly Color HorseColor = new(0.3f, 0.22f, 0.15f);
    private static readonly Color QuiverColor = new(0.42f, 0.27f, 0.15f);
    private static readonly Color BoltColor = new(0.3f, 0.23f, 0.15f);
    private static readonly Color RingColor = new(0.3f, 1f, 0.35f);
    private static readonly Color CamoColor = new("#2f4a2a");     // 숲 은신 때 섞는 색 (유닛 재질은 정점 색을 sRGB 로 받는다)
    private static readonly Color ConcealRingColor = new(0.12f, 0.32f, 0.2f);

    private enum Act { Idle, Walk, Attack, Hit, Die }

    // 자세 계산 입력 (단계로 끊은 값)
    private Act _pAct;
    private float _pPhase, _pK, _pTau;
    private bool _pMoving, _pGallop, _pCouch, _pSimple;

    /// <summary>화면에 이 수 이상 보이면 단순하게 그린다 (말 다리 한 마디, 대기 단계 축소).</summary>
    public const int CrowdedThreshold = 1500;
    private const int CrowdedIdleStride = 4;   // 대기 16단계 → 4단계
    /// <summary>지난 프레임에 보인 유닛이 많았는지. UnitRenderer 가 프레임마다 정한다.</summary>
    public static bool Crowded;

    /// <summary>보병 걸음 특성: 보폭·숙임·낮춤·발 들기·발 간격·몸 들썩임·팔 흔들기.</summary>
    private readonly record struct Gait(float S, float Lean, float Drop, float Lift, float Fx, float Bob, float Arm);

    private static Gait GaitOf(string w) => w switch
    {
        "spear" => new(0.65f, 0.12f, 0.04f, 0.12f, 0.1f, 0.025f, 0.2f),
        "sword" => new(0.6f, 0.05f, 0f, 0.11f, 0.09f, 0.02f, 0.35f),
        "dagger" => new(0.55f, 0.3f, 0.1f, 0.1f, 0.1f, 0.02f, 0.3f),
        "hammer" => new(0.55f, 0.06f, 0.02f, 0.1f, 0.14f, 0.05f, 0.45f),
        "dagger1" => new(0.9f, 0.1f, 0f, 0.17f, 0.08f, 0.03f, 0.75f),
        "bow" => new(0.65f, 0.04f, 0f, 0.12f, 0.09f, 0.02f, 0.45f),
        "longbow" => new(0.62f, 0.04f, 0f, 0.12f, 0.09f, 0.02f, 0.4f),
        _ => new(0.6f, 0.05f, 0.02f, 0.11f, 0.1f, 0.025f, 0.3f),   // crossbow
    };

    /// <summary>병종의 동작 종류. 보병은 무기별, 기병은 병종별.</summary>
    private static string MotionKeyOf(UnitStats s)
    {
        {
            if (s.Mounted)
                return s.Key is "sword_cav" or "lancer" or "horse_archer" or "heavy_cav" or "scout_cav" ? s.Key
                    : s.Weapon switch { WeaponKind.Spear => "lancer", WeaponKind.Bow => "horse_archer", WeaponKind.Hammer => "heavy_cav", _ => "sword_cav" };
            if (s.Key == "scout") return "dagger1";
            return s.Weapon switch
            {
                WeaponKind.Spear => "spear",
                WeaponKind.Sword => "sword",
                WeaponKind.Dagger => "dagger",
                WeaponKind.Hammer => "hammer",
                WeaponKind.Bow => "bow",
                WeaponKind.Longbow => "longbow",
                _ => "crossbow",
            };
        }
    }

    /// <summary>공격 동작 주기 중 실제 타격(발사)이 일어나는 지점 (0~1).</summary>
    private static float StrikePoint(string m) => m switch
    {
        "spear" => 0.42f,
        "sword" => 0.55f,
        "dagger" or "dagger1" => 0.2f,
        "hammer" => 0.55f,
        "bow" or "longbow" or "horse_archer" => 0.75f,
        "crossbow" => 0.17f,
        "lancer" => 0.6f,
        "heavy_cav" => 0.55f,
        _ => 0.5f,   // sword_cav, scout_cav
    };

    /// <summary>
    /// 지금 동작 상태에 맞는 자세를 고른다. 동작 값을 단계로 끊은 키로 공유 캐시를 찾고, 없을 때만 새로 계산한다.
    /// </summary>
    public void RebuildPose()
    {
        var s = Unit.Stats;
        string m = _motion;
        float cd = Math.Max(0.1f, s.AttackCooldown), strike = _strike, tsa = Unit.TimeSinceAttack;
        bool hasTarget = Unit.AttackTargetId.HasValue;
        bool moving = _swingAmount > 0.5f;
        bool attackAnim = tsa < cd * (1f - strike) || (hasTarget && !moving && tsa < cd * 2.5f);

        Act act;
        int a = 0, b = 0, flags = 0;
        if (s.Mounted)
        {
            if (moving) flags |= 1;
            if (moving && (hasTarget || m == "scout_cav")) flags |= 2;
            if (hasTarget && m == "lancer") flags |= 4;
            if (Crowded) flags |= 8;
            if (moving)
            {
                float cps = (flags & 2) != 0 ? 2.3f : m == "heavy_cav" ? 1.0f : 1.3f;
                float cycle = Unit.DistanceTravelled / (s.MoveSpeed / cps);
                b = (int)((cycle - Mathf.Floor(cycle)) * PhaseSteps) % PhaseSteps;
            }
        }

        if (IsDying)
        {
            act = Act.Die;
            a = Math.Min(DieSteps, (int)(_deathTime / 0.35f * DieSteps));
            b = flags = 0;
        }
        else if (attackAnim && (!moving || s.Mounted))
        {
            act = Act.Attack;
            // 공격 직후: 타격 지점부터 진행. 쿨다운이 끝났는데 아직 안 쳤으면 타격 직전 자세로 기다린다
            float k = tsa < cd ? (tsa / cd + strike) % 1f : Math.Max(0f, strike - 0.04f);
            a = Math.Min(AttackSteps - 1, (int)(k * AttackSteps));
        }
        else if (_hitTime < HitAnimTime)
        {
            act = Act.Hit;
            a = Math.Min(HitSteps - 1, (int)(_hitTime / HitAnimTime * HitSteps));
        }
        else if (moving)
        {
            act = Act.Walk;
            if (!s.Mounted)
            {
                float cycle = Unit.DistanceTravelled / _walkCycle;
                a = (int)((cycle - Mathf.Floor(cycle)) * PhaseSteps) % PhaseSteps;
            }
        }
        else
        {
            act = Act.Idle;
            float t = (_clock + _idleOffset) % IdlePeriod;
            a = Math.Min(IdleSteps - 1, (int)(t / IdlePeriod * IdleSteps));
            if (Crowded) a -= a % CrowdedIdleStride;   // 많을 때는 대기 단계를 성기게 나눠 같은 자세를 더 나눠 쓴다
        }

        int key = (int)act | a << 3 | b << 9 | flags << 15;
        if (_poses.TryGetValue(key, out var cached))
        {
            _pose = cached;
            return;
        }

        if (_cachedPoses >= MaxCachedPoses)
        {
            foreach (var set in PoseCache.Values) set.Clear();
            _cachedPoses = 0;
        }

        _pAct = act;
        _pMoving = (flags & 1) != 0;
        _pGallop = (flags & 2) != 0;
        _pCouch = (flags & 4) != 0;
        _pSimple = (flags & 8) != 0;
        _pK = act == Act.Attack ? (a + 0.5f) / AttackSteps : 0f;
        _pPhase = s.Mounted ? (float)b / PhaseSteps * Tau : act == Act.Walk ? (float)a / PhaseSteps * Tau : 0f;
        _pTau = act switch
        {
            Act.Idle => (float)a / IdleSteps * IdlePeriod,
            Act.Hit => (a + 0.5f) / HitSteps * HitAnimTime,
            Act.Die => (float)a / DieSteps * 0.35f,
            _ => 0f,
        };
        _building = new Pose();
        if (s.Mounted) PoseMounted(m);
        else PoseInfantry(m);
        _poses[key] = _building;
        _cachedPoses++;
        _pose = _building;
    }

    /// <summary>사망: 보병은 앞이나 뒤로, 기병은 말과 함께 옆으로 쓰러진다 (자세 위에 곱하는 회전).</summary>
    private Transform3D DeathFall()
    {
        if (Unit.Stats.Mounted)
        {
            float f = Seg(_deathTime, 0.15f, 0.8f) * Mathf.Pi / 2f * 0.95f;
            return AroundPivot(new Basis(Vector3.Back, -f), new Vector3(0.45f, 0, 0));
        }
        string m = _motion;
        bool fwd = m is "spear" or "hammer" or "crossbow" or "dagger";
        float fall = Seg(_deathTime, 0.3f, 0.85f) * Mathf.Pi / 2f * 0.92f;
        return AroundPivot(new Basis(Vector3.Right, fwd ? -fall : fall), new Vector3(0, 0, fwd ? -0.15f : 0.2f));
    }

    private static Transform3D AroundPivot(Basis b, Vector3 pivot) => new(b, pivot - b * pivot);

    // ── 수학 ──

    private static float Ease(float x) { x = Mathf.Clamp(x, 0f, 1f); return x * x * (3f - 2f * x); }
    private static float Seg(float k, float a, float b) => Ease((k - a) / (b - a));
    private static float Mix(float a, float b, float t) => a + (b - a) * t;
    private static Vector3 V(float x, float y, float z) => new(x, y, z);

    /// <summary>c 를 지나는 X축 회전. 양수면 위쪽이 앞(-Z)으로 숙여진다.</summary>
    private static Vector3 RotX(Vector3 p, Vector3 c, float g)
    {
        float dy = p.Y - c.Y, dz = p.Z - c.Z, co = MathF.Cos(g), si = MathF.Sin(g);
        return new Vector3(p.X, c.Y + co * dy + si * dz, c.Z + co * dz - si * dy);
    }

    /// <summary>c 를 지나는 Y축 회전 (상체 비틀기).</summary>
    private static Vector3 RotY(Vector3 p, Vector3 c, float g)
    {
        float dx = p.X - c.X, dz = p.Z - c.Z, co = MathF.Cos(g), si = MathF.Sin(g);
        return new Vector3(c.X + co * dx + si * dz, p.Y, c.Z - si * dx + co * dz);
    }

    /// <summary>두 마디 IK: a 에서 b 로 뻗을 때 관절 위치와 실제 끝점. pole 쪽으로 관절이 굽는다.</summary>
    private static (Vector3 Joint, Vector3 End) Ik(Vector3 a, Vector3 b, float l1, float l2, Vector3 pole)
    {
        var d = b - a;
        float dist = d.Length(), max = l1 + l2 - 1e-3f;
        if (dist > max) { b = a + d * (max / dist); dist = max; }
        if (dist < 1e-4f) return (a + pole.Normalized() * l1, b);
        var dn = d / dist;
        float x = (l1 * l1 - l2 * l2 + dist * dist) / (2f * dist), h = MathF.Sqrt(Math.Max(0f, l1 * l1 - x * x));
        var p = pole - dn * pole.Dot(dn);
        p = p.Length() < 1e-4f ? Vector3.Forward : p.Normalized();
        return (a + dn * x + p * h, b);
    }

    /// <summary>키 프레임: 시점, 손(잡는 곳) 위치, 무기 각도(앞 수평 기준, 위로 +), 옆 기울기.</summary>
    private readonly record struct Key(float T, Vector3 P, float A, float S);

    private static Key Interp(float k, params Key[] fr)
    {
        if (k <= fr[0].T) return fr[0];
        for (int i = 1; i < fr.Length; i++)
        {
            if (k > fr[i].T) continue;
            float t = Ease((k - fr[i - 1].T) / (fr[i].T - fr[i - 1].T));
            var a = fr[i - 1];
            var b = fr[i];
            return new Key(k, a.P.Lerp(b.P, t), Mix(a.A, b.A, t), Mix(a.S, b.S, t));
        }
        return fr[^1];
    }

    private static Vector3 WeaponDir(Key p) => new Vector3(p.S, MathF.Sin(p.A), -MathF.Cos(p.A)).Normalized();

    // ── 상체 ──

    /// <summary>상체 좌표계: 엉덩이에서 숙임(lean)·비틀기(yaw)를 적용한 몸통 기준.</summary>
    private sealed class Torso
    {
        public Vector3 Hip, SC, SL, SR, HeadC;
        public float Lean, Yaw;
        public Vector3 TV(Vector3 v) => RotY(RotX(v, Vector3.Zero, Lean), Vector3.Zero, Yaw);
        public Vector3 T(Vector3 v) => SC + TV(v);
        public Vector3 T(float x, float y, float z) => SC + TV(new Vector3(x, y, z));
        public Vector3 Hang(int side, float a) => T(side * 0.2f, -0.56f * MathF.Cos(a), -0.56f * MathF.Sin(a));
    }

    private readonly record struct Hands(Vector3 L, Vector3 R, Action<Vector3, Vector3>? Draw);

    private void Upper(Vector3 hip, float lean, float yaw, Func<Torso, Hands> hands)
    {
        var tr = new Torso { Hip = hip, Lean = lean, Yaw = yaw };
        var td = tr.TV(Vector3.Up);
        tr.SC = hip + td * 0.5f;
        var neck = hip + td * 0.59f;
        tr.HeadC = hip + td * 0.73f;
        tr.SL = tr.T(-0.13f, 0, 0);
        tr.SR = tr.T(0.13f, 0, 0);
        Bone(hip, neck, _team);
        Bone(tr.SL, tr.SR, _team);
        Add(PartMesh.Head, new Transform3D(Basis.Identity, tr.HeadC), _team);
        // 투구는 게임 화면 크기에서 거의 안 보여 부품 수를 아끼려고 그리지 않는다 (중장갑만 몸통 갑옷)
        if (Unit.Stats.Armor == ArmorType.Heavy)
            Box(hip + td * 0.27f, new Basis(tr.TV(Vector3.Right), td, tr.TV(Vector3.Back)), new Vector3(0.36f, 0.5f, 0.24f), _armorColor);

        var h = hands(tr);
        var eL = Ik(tr.SL, h.L, UA, FA, tr.TV(V(-0.6f, -0.25f, 0.7f)));
        var eR = Ik(tr.SR, h.R, UA, FA, tr.TV(V(0.6f, -0.25f, 0.7f)));
        Bone(tr.SL, eL.Joint, _team); Bone(eL.Joint, eL.End, _team);
        Bone(tr.SR, eR.Joint, _team); Bone(eR.Joint, eR.End, _team);
        h.Draw?.Invoke(eL.End, eR.End);
    }

    // ── 무기 그리기 ──

    private void Blade(Vector3 hand, Vector3 dir, float length, float thick = 1.5f)
        => Bone(hand, hand + dir * length, Steel, thick);

    private void SpearAt(Vector3 from, Vector3 dir, float length)
    {
        Bone(from, from + dir * (length - 0.2f), Wood, 1.1f);
        Bone(from + dir * (length - 0.25f), from + dir * length, Steel, 2.2f);
    }

    private void HammerAt(Vector3 grip, Vector3 dir)
    {
        Bone(grip - dir * 0.32f, grip + dir * 0.8f, Wood, 1.3f);
        BoxAlong(grip + dir * 0.72f, dir, 0.18f, 0.32f, 0.18f, Steel);
    }

    private void DrawBow(Vector3 grip, Vector3 aim, Vector3 up, float half, Vector3 nock, float bend)
    {
        var back = aim * (-(0.06f + bend * 0.18f) * half);
        var top = grip + up * half + back;
        var bot = grip - up * half + back;
        Bone(grip, top, Wood, 1.1f); Bone(grip, bot, Wood, 1.1f);
        Bone(top, nock, BowString, 0.3f); Bone(nock, bot, BowString, 0.3f);
    }

    private void Arrow(Vector3 tail, Vector3 dir)
    {
        Bone(tail, tail + dir * 0.7f, Wood, 0.55f);
        Bone(tail + dir * 0.62f, tail + dir * 0.75f, Steel, 1.1f);
    }

    private void Quiver(Torso c)
    {
        var s = c.T(0.04f, -0.38f, 0.15f);
        var e = c.T(0.15f, 0.14f, 0.18f);
        var dir = (e - s).Normalized();
        BoxAlong(s, dir, (e - s).Length(), 0.11f, 0.11f, QuiverColor);
    }

    /// <summary>활 쏘기 (궁병·장궁병·기마궁수): 화살통에서 꺼냄 → 걸기 → 당기기 → 놓기 → 내리기.</summary>
    private Hands ArcherHands(Torso c, float k, Vector3 aimDir, bool isLong, bool quiver)
    {
        float half = isLong ? 0.92f : Unit.Stats.Mounted ? 0.48f : 0.6f, dmax = isLong ? 0.74f : 0.6f;
        var aim = aimDir.Normalized();
        var up = aim.Cross(Vector3.Up).Cross(aim).Normalized();
        if (up.Y < 0) up = -up;
        float raise = k < 0.2f ? Mix(0.25f, 0.35f, Ease(k / 0.2f)) : k < 0.35f ? Mix(0.35f, 1f, Seg(k, 0.2f, 0.35f)) : k < 0.85f ? 1f : Mix(1f, 0.4f, Seg(k, 0.85f, 1f));
        var L = c.T(-0.2f, -0.45f, -0.25f).Lerp(c.SL + aim * 0.6f, raise);
        var restR = c.T(0.2f, -0.5f, -0.05f);
        var quiv = c.T(0.14f, 0.22f, 0.22f);
        var released = L - aim * (dmax + 0.12f) - aim.Cross(Vector3.Up) * 0.1f;
        float d = 0.08f;
        Vector3 R;
        if (k < 0.2f) R = restR.Lerp(quiv, Seg(k, 0f, 0.2f));
        else if (k < 0.35f) R = quiv.Lerp(L - aim * 0.08f, Seg(k, 0.2f, 0.35f));
        else if (k < 0.75f) { d = Mix(0.08f, dmax, Seg(k, 0.35f, 0.72f)); R = L - aim * d + V(0, 0.02f, 0); }
        else if (k < 0.8f) R = released;
        else R = released.Lerp(restR, Seg(k, 0.8f, 1f));
        bool drawing = k >= 0.28f && k < 0.75f;
        float bend = drawing ? (d - 0.08f) / (dmax - 0.08f) : 0f;
        return new Hands(L, R, (gl, gr) =>
        {
            var bowUp = raise > 0.6f ? up : V(0, 1, -0.25f).Normalized().Lerp(up, raise).Normalized();
            DrawBow(gl, aim, bowUp, half, drawing ? gr : gl - aim * 0.06f, bend);
            if (drawing) Arrow(gr, aim);
            if (quiver) Quiver(c);
        });
    }

    // ── 보병 ──

    private void PoseInfantry(string w)
    {
        var G = GaitOf(w);
        var act = _pAct;
        float ph = _pPhase, k = _pK, tau = _pTau;
        bool walk = act == Act.Walk;
        float hitF = act == Act.Hit ? (tau < 0.35f ? MathF.Sin(Mathf.Pi * 0.5f * tau / 0.35f) : Math.Max(0f, 1f - (tau - 0.35f) / 0.7f)) : 0f;
        var bse = act == Act.Die ? Act.Idle : act;
        float idleW = Tau / IdlePeriod;

        var hip = V(0, 0.95f - G.Drop, 0);
        float lean = G.Lean, yaw = 0;
        var fL = V(-G.Fx, 0, -0.06f);
        var fR = V(G.Fx, 0, 0.08f);
        if (walk)
        {
            hip.Y += G.Bob * MathF.Cos(2 * ph);
            fL = V(-G.Fx, G.Lift * Math.Max(0f, MathF.Cos(ph)), -(G.S / 2) * MathF.Sin(ph));
            fR = V(G.Fx, G.Lift * Math.Max(0f, MathF.Cos(ph + Mathf.Pi)), -(G.S / 2) * MathF.Sin(ph + Mathf.Pi));
        }
        if (bse == Act.Idle) { hip.Y += 0.008f * MathF.Sin(tau * idleW * 2); hip.X = 0.015f * MathF.Sin(tau * idleW); }
        float sw = walk ? G.Arm * MathF.Sin(ph) : 0f;
        Func<Torso, Hands> hands;

        switch (w)
        {
            case "spear":
                if (bse == Act.Attack)
                {
                    float th = k < 0.3f ? -0.25f * Ease(k / 0.3f) : k < 0.45f ? Mix(-0.25f, 0.5f, Ease((k - 0.3f) / 0.15f)) : Mix(0.5f, 0f, Ease((k - 0.45f) / 0.55f));
                    fL = V(-0.12f, 0, -0.32f); fR = V(0.13f, 0, 0.3f);
                    lean = 0.22f + th * 0.35f; hip.Z = -th * 0.25f; hip.Y -= 0.06f;
                    hands = c =>
                    {
                        var r = c.T(0.1f, -0.3f, 0.05f) + V(0, 0, -th * 0.45f);
                        var l = r + V(-0.14f, 0.05f, -0.45f);
                        var dir = (l - r).Normalized();
                        return new Hands(l, r, (_, _) => SpearAt(r - dir * 0.5f, dir, 2.5f));
                    };
                }
                else if (bse == Act.Idle)
                {
                    // 창 끝을 땅에 대고 앞으로 세워 기병을 막는 자세
                    hip.Y -= 0.16f; lean = 0.3f; fL = V(-0.13f, 0, -0.3f); fR = V(0.12f, 0, 0.32f);
                    var butt = V(0.16f, 0, 0.55f);
                    var dir = V(-0.06f, 0.42f, -1f).Normalized();
                    hands = _ => new Hands(butt + dir * 1.35f, butt + dir * 0.85f, (_, _) => SpearAt(butt, dir, 2.6f));
                }
                else
                {
                    hands = c =>
                    {
                        var r = c.T(0.16f, -0.32f, -0.12f);
                        var l = c.T(-0.02f, -0.06f, -0.3f);
                        var dir = (l - r).Normalized();
                        return new Hands(l, r, (_, _) => SpearAt(r - dir * 0.6f, dir, 2.5f));
                    };
                }
                break;

            case "sword":
            {
                float push = bse == Act.Attack && k < 0.25f ? MathF.Sin(Mathf.Pi * k / 0.25f) : 0f;
                if (bse == Act.Attack)
                {
                    fL = V(-0.1f, 0, -0.25f); fR = V(0.12f, 0, 0.22f);
                    lean = 0.08f + 0.12f * push + 0.18f * Seg(k, 0.45f, 0.58f) * (1 - Seg(k, 0.65f, 1f)) - 0.05f * Seg(k, 0.25f, 0.42f) * (1 - Seg(k, 0.45f, 0.58f));
                }
                if (bse == Act.Idle) { fL = V(-0.1f, 0, -0.18f); fR = V(0.11f, 0, 0.16f); }
                hands = c =>
                {
                    var l = c.T(-0.1f, -0.22f, -0.3f - 0.2f * push);
                    if (bse == Act.Hit) l = l.Lerp(c.T(-0.05f, 0.04f, -0.34f), hitF);
                    var guard = new Key(0, c.T(0.2f, -0.25f, -0.2f), 0.6f, 0);
                    Key p;
                    if (bse == Act.Attack)
                        p = Interp(k, guard, guard with { T = 0.25f }, new Key(0.42f, c.T(0.16f, 0.32f, 0.05f), 2.0f, 0), new Key(0.58f, c.T(-0.05f, -0.32f, -0.38f), -0.7f, -0.45f), guard with { T = 1f });
                    else if (walk) p = new Key(0, c.Hang(1, sw * 0.7f), -1.1f, 0);
                    else p = new Key(0, c.T(0.22f, -0.25f, -0.15f), 0.75f, 0);
                    var dir = WeaponDir(p);
                    return new Hands(l, p.P, (gl, gr) =>
                    {
                        Disc(gl + V(-0.03f, 0, -0.05f), c.TV(V(0, 0.1f, -1)), 0.3f, _shieldColor);
                        Blade(gr - dir * 0.1f, dir, 0.95f);
                    });
                };
                break;
            }

            case "dagger":
            case "dagger1":
            {
                bool dual = w == "dagger";
                float jR = bse == Act.Attack && k < 0.35f ? MathF.Sin(Mathf.Pi * k / 0.35f) : 0f;
                float jL = dual && bse == Act.Attack && k >= 0.5f && k < 0.85f ? MathF.Sin(Mathf.Pi * (k - 0.5f) / 0.35f) : 0f;
                if (bse == Act.Attack) { fL = V(-0.1f, 0, -0.22f); fR = V(0.12f, 0, 0.2f); hip.Y += 0.025f * MathF.Sin(k * Mathf.Pi * 4); lean = dual ? 0.32f : 0.2f; }
                if (bse == Act.Idle && dual) { lean = 0.28f; hip.Y += 0.03f * MathF.Abs(MathF.Sin(tau * idleW * 4)); hip.X = 0.03f * MathF.Sin(tau * idleW * 2); }
                if (bse == Act.Idle && !dual) { yaw = 0.75f * MathF.Sin(tau * idleW); lean = 0.02f; }   // 정찰병: 좌우를 살핀다
                hands = c =>
                {
                    Vector3 l, r;
                    bool scanning = bse == Act.Idle && !dual;
                    if (walk && !dual) { l = c.Hang(-1, -sw); r = c.Hang(1, sw); }
                    else if (scanning) { l = c.Hang(-1, 0.05f); r = c.T(0.05f, 0.27f, -0.2f); }   // 손을 이마에
                    else
                    {
                        l = dual ? c.T(-0.16f, -0.3f, -0.28f + (walk ? 0.12f * MathF.Sin(ph) : 0f)) + V(0, 0.1f * jL, -0.38f * jL) : c.Hang(-1, 0.1f);
                        r = c.T(0.16f, -0.32f, -0.24f - (walk ? 0.12f * MathF.Sin(ph) : 0f)) + V(0, 0.1f * jR, -0.38f * jR);
                    }
                    var dir = V(0, -0.15f, -1).Normalized();
                    return new Hands(l, r, (gl, gr) =>
                    {
                        if (!scanning) Blade(gr, dir, dual ? 0.3f : 0.24f, 1.3f);
                        if (dual) Blade(gl, dir, 0.3f, 1.3f);
                    });
                };
                break;
            }

            case "hammer":
                if (bse == Act.Attack)
                {
                    float r0 = Seg(k, 0f, 0.45f), s0 = Seg(k, 0.45f, 0.58f), rec = Seg(k, 0.62f, 1f);
                    fL = V(-0.16f, 0, -0.25f); fR = V(0.15f, 0, 0.2f);
                    lean = 0.08f - 0.2f * r0 * (1 - s0) + 0.5f * s0 * (1 - rec);
                    hip.Y -= 0.14f * s0 * (1 - rec);
                }
                if (bse == Act.Idle) lean = 0.12f;
                hands = c =>
                {
                    if (bse == Act.Attack)
                    {
                        var ready = new Key(0, c.T(0.05f, -0.3f, -0.3f), 1.0f, 0);
                        var smash = new Key(0.58f, c.T(0.03f, -0.4f, -0.45f), -0.95f, 0);
                        var p = Interp(k, ready, new Key(0.45f, c.T(0.04f, 0.42f, 0.12f), 2.3f, 0), smash, smash with { T = 0.62f }, ready with { T = 1f });
                        var dir = WeaponDir(p);
                        return new Hands(p.P - dir * 0.22f, p.P, (_, _) => HammerAt(p.P, dir));
                    }
                    if (bse == Act.Idle)
                    {
                        // 망치 머리를 땅에 대고 자루 끝에 두 손을 얹는다
                        var head = V(0.03f, 0.1f, -0.5f);
                        var up = V(0, 1, 0.12f).Normalized();
                        return new Hands(head + up * 0.86f + V(-0.05f, 0, 0), head + up * 0.9f + V(0.05f, 0, 0), (_, _) =>
                        {
                            Bone(head, head + up * 0.98f, Wood, 1.3f);
                            BoxAlong(head + V(0, -0.09f, 0), Vector3.Up, 0.18f, 0.32f, 0.18f, Steel);
                        });
                    }
                    // 걷기·피격: 망치를 어깨에 멘다
                    var g = c.T(0.17f, 0.02f, -0.15f);
                    var dirW = V(0.05f, 0.55f, 0.83f).Normalized();
                    return new Hands(c.Hang(-1, -sw), g, (_, _) =>
                    {
                        Bone(g - dirW * 0.15f, g + dirW * 0.8f, Wood, 1.3f);
                        BoxAlong(g + dirW * 0.72f, dirW, 0.18f, 0.32f, 0.18f, Steel);
                    });
                };
                break;

            case "bow":
            case "longbow":
            {
                bool isLong = w == "longbow";
                float e = isLong ? 0.38f : 0.06f;
                if (bse == Act.Attack)
                {
                    fL = V(-0.05f, 0, -0.2f); fR = V(0.14f, 0, 0.18f); yaw = -0.85f; lean = isLong ? -0.12f : 0.02f;
                    hands = c => ArcherHands(c, k, V(0, MathF.Sin(e), -MathF.Cos(e)), isLong, true);
                }
                else
                {
                    hands = c =>
                    {
                        var l = walk ? c.Hang(-1, -sw) : c.T(-0.2f, -0.5f, -0.12f);
                        var r = walk ? c.Hang(1, sw) : c.Hang(1, 0.05f);
                        return new Hands(l, r, (gl, _) =>
                        {
                            var aim = V(0, 0.25f, -1).Normalized();
                            DrawBow(gl, aim, V(0, 1, -0.25f).Normalized(), isLong ? 0.92f : 0.6f, gl - aim * 0.06f, 0f);
                            Quiver(c);
                        });
                    };
                }
                break;
            }

            default:   // crossbow
            {
                float span = 0;
                if (bse == Act.Attack)
                {
                    fL = V(-0.1f, 0, -0.18f); fR = V(0.12f, 0, 0.15f);
                    span = Seg(k, 0.3f, 0.38f) * (1 - Seg(k, 0.72f, 0.8f));
                    float recoil = k > 0.15f && k < 0.22f ? MathF.Sin(Mathf.Pi * (k - 0.15f) / 0.07f) : 0f;
                    lean = 0.05f - 0.12f * recoil + 0.55f * span;
                    hip.Y -= 0.06f * span;
                    fR = fR.Lerp(V(0.06f, 0.12f, -0.52f), span);   // 오른발로 석궁 앞 등자를 밟는다
                }
                hands = c =>
                {
                    var aimB = c.T(0.1f, 0f, -0.05f);
                    var aimF = aimB + V(0, 0, -0.8f);
                    var gF = V(0.04f, 0.06f, -0.6f);
                    var gB = gF + V(0, 1, 0.25f).Normalized() * 0.8f;
                    Vector3 B, F;
                    float cock = 1;
                    bool bolt = false;
                    if (bse == Act.Attack)
                    {
                        float down = Seg(k, 0.2f, 0.35f) * (1 - Seg(k, 0.75f, 1f));
                        B = aimB.Lerp(gB, down); F = aimF.Lerp(gF, down);
                        cock = k < 0.15f ? 1 : k < 0.4f ? 0 : k < 0.72f ? Seg(k, 0.4f, 0.72f) : 1;
                        bolt = k < 0.15f || k > 0.75f;
                    }
                    else if (bse == Act.Idle)
                    {
                        var dI = V(0.05f, 0.6f, 0.8f).Normalized();
                        var hI = c.T(0.17f, 0f, -0.12f);
                        B = hI - dI * 0.25f; F = hI + dI * 0.55f;
                    }
                    else
                    {
                        var hR0 = c.T(0.15f, -0.3f, -0.2f);
                        var dW = (c.T(-0.1f, -0.05f, -0.32f) - hR0).Normalized();
                        B = hR0 - dW * 0.25f; F = B + dW * 0.8f;
                    }
                    var sd = (F - B).Normalized();
                    var side = Vector3.Right;
                    var nut = (F - sd * 0.08f).Lerp(F - sd * 0.36f, cock);
                    Vector3 l, r;
                    if (bse == Act.Attack && k > 0.38f && k < 0.74f) { r = nut + side * 0.14f; l = nut - side * 0.14f; }
                    else if (bse == Act.Idle) { r = B + sd * 0.25f; l = c.Hang(-1, 0.05f); }
                    else { r = B + sd * 0.22f + V(0.02f, -0.05f, 0); l = B + sd * 0.5f + V(-0.02f, -0.04f, 0); }
                    return new Hands(l, r, (_, _) =>
                    {
                        Bone(B, F, Wood, 1.7f);
                        var tipA = F + side * 0.36f - sd * 0.06f;
                        var tipB = F - side * 0.36f - sd * 0.06f;
                        Bone(tipA, tipB, Wood, 1.2f);
                        Bone(tipA, nut, BowString, 0.3f); Bone(nut, tipB, BowString, 0.3f);
                        if (bolt) Bone(nut, nut + sd * 0.34f, BoltColor, 0.8f);
                    });
                };
                break;
            }
        }

        if (hitF > 0)
        {
            lean -= 0.35f * hitF;
            hip += V(0, -0.03f * hitF, 0.15f * hitF);
            fR += V(0, 0, 0.1f * hitF);
        }
        if (act == Act.Die)
        {
            // 무릎이 꺾이며 주저앉는다 (쓰러지는 회전은 Emit 에서 곱한다)
            bool fwd = w is "spear" or "hammer" or "crossbow" or "dagger";
            float c0 = Seg(tau, 0f, 0.35f);
            hip += V(0, -0.3f * c0, fwd ? -0.05f * c0 : 0.08f * c0);
            lean += (fwd ? 0.35f : -0.2f) * c0;
        }

        // 다리 (IK, 무릎은 앞으로)
        var hL = hip + V(-0.09f, 0, 0);
        var hR = hip + V(0.09f, 0, 0);
        var kL = Ik(hL, fL, TH, SH, V(-0.15f, 0.1f, -1));
        var kR = Ik(hR, fR, TH, SH, V(0.15f, 0.1f, -1));
        Bone(hL, kL.Joint, _team); Bone(kL.Joint, kL.End, _team);
        Bone(hR, kR.Joint, _team); Bone(kR.Joint, kR.End, _team);
        Upper(hip, lean, yaw, hands);
    }

    // ── 기병 ──

    private void PoseMounted(string m)
    {
        var act = _pAct;
        bool moving = _pMoving, gallop = _pGallop;
        float ph = _pPhase, k = _pK, tau = _pTau;
        float idleW = Tau / IdlePeriod;
        float hitF = act == Act.Hit ? (tau < 0.35f ? MathF.Sin(Mathf.Pi * 0.5f * tau / 0.35f) : Math.Max(0f, 1f - (tau - 0.35f) / 0.7f)) : 0f;
        float by = moving ? (gallop ? 0.07f * MathF.Cos(ph) : 0.04f * MathF.Cos(2 * ph)) : 0.012f * MathF.Sin(tau * idleW * 2);
        float nod = moving ? 0.06f * MathF.Sin(gallop ? ph : 2 * ph) : act == Act.Idle ? 0.05f * MathF.Sin(tau * idleW) - 0.03f : 0f;

        // 피격: 말이 앞발을 살짝 든다 (뒷다리 쪽을 축으로)
        var rear = hitF > 0 ? AroundPivot(new Basis(Vector3.Right, 0.18f * hitF), V(0, 0, 0.55f)) : Transform3D.Identity;
        Vector3 B(float x, float y, float z) => rear * new Vector3(x, y + by, z);

        // 말
        var chest = B(0, 1.3f, -0.62f);
        var rump = B(0, 1.33f, 0.62f);
        var poll = B(0, 1.98f + nod, -1.02f);
        var muz = B(0, 1.66f + nod * 1.5f, -1.38f);
        Bone(chest, rump, HorseColor, 3.0f);
        Bone(B(0, 1.42f, -0.7f), poll, HorseColor, 2.1f);
        Bone(poll, muz, HorseColor, 1.8f);
        Bone(rump, rump + V(0.1f * MathF.Sin(tau * idleW * 2), -0.42f, 0.3f), HorseColor, 1.0f);
        if (Unit.Stats.Armor == ArmorType.Heavy)   // 말 갑옷
            Box(B(0, 1.33f, 0), Basis.Identity, new Vector3(0.42f, 0.4f, 1.24f), _armorColor);

        float st = gallop ? 0.9f : 0.5f, lift = gallop ? 0.28f : 0.16f;
        // 다리: 좌우, 앞뒤 위치, 위상, 앞다리 여부 (속보: 대각선 짝, 습보: 앞뒤 짝을 조금 어긋나게)
        Span<(float X, float Z, float P, bool Front)> legs = stackalloc (float, float, float, bool)[4]
        {
            (-0.14f, -0.5f, 0f, true),
            (0.14f, -0.5f, gallop ? 0.5f : Mathf.Pi, true),
            (-0.14f, 0.52f, Mathf.Pi, false),
            (0.14f, 0.52f, gallop ? Mathf.Pi + 0.5f : 0f, false),
        };
        foreach (var l in legs)
        {
            var top = B(l.X, 1.22f, l.Z);
            float u = ph + l.P;
            var foot = rear * V(l.X, moving ? lift * Math.Max(0f, MathF.Cos(u)) : 0f, l.Z - (moving ? st / 2 * MathF.Sin(u) : 0f));
            if (_pSimple)
            {
                Bone(top, foot, HorseColor, 1.3f);   // 많을 때: 관절 없이 한 마디
                continue;
            }
            var kn = Ik(top, foot, 0.62f, 0.66f, l.Front ? Vector3.Forward : Vector3.Back);
            Bone(top, kn.Joint, HorseColor, 1.4f);
            Bone(kn.Joint, kn.End, HorseColor, 1.2f);
        }

        // 기수
        bool jockey = m == "scout_cav" && gallop;   // 등자에 서서 몸을 숙인다
        var hip = B(0, 1.55f + (jockey ? 0.14f : 0f), 0.05f);
        float lean = jockey ? 0.55f : 0.05f, yaw = 0;
        if (m == "lancer" && _pCouch) lean = 0.35f;
        if (act == Act.Idle && m == "scout_cav") yaw = 0.8f * MathF.Sin(tau * idleW);
        if (m == "horse_archer" && act == Act.Attack) yaw = 0.25f;
        lean -= 0.35f * hitF;
        var fL = B(-0.27f, 1.0f, -0.02f);
        var fR = B(0.27f, 1.0f, -0.02f);
        var hL = hip + V(-0.1f, 0, 0);
        var hR = hip + V(0.1f, 0, 0);
        var kL = Ik(hL, fL, TH, SH, V(-0.3f, 0.2f, -1));
        var kR = Ik(hR, fR, TH, SH, V(0.3f, 0.2f, -1));
        Bone(hL, kL.Joint, _team); Bone(kL.Joint, kL.End, _team);
        Bone(hR, kR.Joint, _team); Bone(kR.Joint, kR.End, _team);

        Vector3 Reins(Torso c) => c.T(-0.05f, -0.36f, -0.36f);
        bool attack = act == Act.Attack;
        Func<Torso, Hands> hands;

        switch (m)
        {
            case "lancer":
                hands = c =>
                {
                    float t = _pCouch ? 1f : 0f;
                    float thr = attack ? 0.12f * MathF.Sin(Mathf.Pi * Mathf.Clamp((k - 0.5f) / 0.25f, 0f, 1f)) : 0f;
                    var dir = V(0, 1, -0.18f).Lerp(V(-0.12f, -0.04f, -1), t).Normalized();
                    var r = c.T(0.2f, -0.28f, -0.1f).Lerp(c.T(0.17f, -0.12f, 0.1f), t) + V(0, 0, -thr);
                    return new Hands(Reins(c), r, (gl, _) =>
                    {
                        SpearAt(r - dir * Mix(0.9f, 0.7f, t), dir, 3.0f);
                    });
                };
                break;

            case "horse_archer":
                if (attack)
                    hands = c => ArcherHands(c, k, V(-0.35f, 0.05f, -1f), false, false);
                else
                    hands = c => new Hands(c.T(-0.2f, -0.4f, -0.2f), Reins(c), (gl, gr) =>
                    {
                        var aim = V(0, 0.25f, -1).Normalized();
                        DrawBow(gl, aim, V(0, 1, -0.25f).Normalized(), 0.48f, gl - aim * 0.06f, 0f);
                    });
                break;

            case "heavy_cav":
                hands = c =>
                {
                    var ready = new Key(0, c.T(0.2f, -0.25f, -0.2f), 1.1f, 0);
                    var smash = new Key(0.55f, c.T(0.42f, -0.36f, -0.35f), -0.8f, 0.5f);
                    var p = attack ? Interp(k, ready, new Key(0.4f, c.T(0.22f, 0.4f, 0.1f), 2.4f, 0), smash, smash with { T = 0.62f }, ready with { T = 1f }) : ready;
                    var dir = WeaponDir(p);
                    return new Hands(Reins(c), p.P, (gl, _) =>
                    {
                        Bone(p.P - dir * 0.15f, p.P + dir * 0.8f, Wood, 1.3f);
                        BoxAlong(p.P + dir * 0.72f, dir, 0.18f, 0.32f, 0.18f, Steel);
                    });
                };
                break;

            default:   // sword_cav, scout_cav
            {
                bool shield = m == "sword_cav";
                hands = c =>
                {
                    var guard = new Key(0, c.T(0.22f, -0.25f, -0.18f), 1.2f, 0);
                    Key p;
                    if (attack) p = Interp(k, guard, new Key(0.3f, c.T(0.2f, 0.36f, 0f), 2.2f, 0), new Key(0.55f, c.T(0.45f, -0.38f, -0.15f), -0.9f, 0.6f), guard with { T = 1f });
                    else if (jockey) p = new Key(0, c.T(0.2f, -0.3f, 0.05f), -1.6f, 0);
                    else p = guard;
                    bool scanning = act == Act.Idle && !shield;
                    if (scanning) p = new Key(0, c.T(0.05f, 0.27f, -0.2f), 1.2f, 0);
                    var l = shield ? c.T(-0.12f, -0.22f, -0.26f) : Reins(c);
                    var dir = WeaponDir(p);
                    return new Hands(l, p.P, (gl, gr) =>
                    {
                        if (shield) Disc(gl + V(-0.03f, 0, -0.05f), c.TV(V(0, 0.1f, -1)), 0.28f, _shieldColor);
                        if (!scanning)
                        {
                            Blade(gr - dir * 0.1f, dir, shield ? 0.95f : 0.8f);
                        }
                    });
                };
                break;
            }
        }
        Upper(hip, lean, yaw, hands);
    }
}
