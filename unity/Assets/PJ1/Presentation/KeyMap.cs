using PJ1.Simulation;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PJ1.Presentation
{
    /// <summary>바꿀 수 있는 키 (설계 13-21). 이름이 저장 글에 그대로 쓰이므로 바꾸지 않는다 (차례는 듣는 때 묶음이라 사이에 넣어도 된다: 저장 글은 이름만 씀).</summary>
    public enum GameKey
    {
        Skill1, Skill2, Skill3, Skill4,
        Retreat, Hold, Faster, Slower, IdleProducer,
        Squad1, Squad2, Squad3, Squad4, Squad5, Squad6, Squad7, Squad8, Squad9,
        Scout1, Scout2, Scout3, Scout4, Scout5, Scout6, Scout7, Scout8, Scout9,
        Farm, LumberCamp, Quarry, Lodge, Barracks, Stable, Storehouse, CommandCenter, Fortress, PlainFort, DirtRoad, PavedRoad, Bridge,
    }

    /// <summary>
    /// 키 설정의 규칙 (설계 13-21): 기본 키, 겹침, 저장 글. 화면·입력과 떨어져 있어 그대로 시험한다.
    /// 키는 Input System 키보드 칸 이름("q", "f1", "equals", "1")으로 적고, 빈 글이면 정하지 않은 것이다.
    /// 같은 키라도 함께 눌릴 일이 없는 곳(부대를 골랐을 때의 스킬과 아무것도 고르지 않았을 때의 건설 판)은 겹침이 아니다.
    /// </summary>
    public sealed class KeyMap
    {
        /// <summary>키가 듣는 때: 늘, 병력을 골랐을 때, 특수 칸을 고른 뒤(병력을 고른 상태이기도 함), 건설 판.</summary>
        public enum When { Always, Unit, Scout, Build }

        public static readonly int Count = Enum.GetValues(typeof(GameKey)).Length;

        static readonly (GameKey Key, string Name, string Default)[] Named =
        {
            (GameKey.Skill1, "스킬 1", "q"), (GameKey.Skill2, "스킬 2", "w"), (GameKey.Skill3, "스킬 3", "e"), (GameKey.Skill4, "스킬 4", "r"),
            (GameKey.Retreat, "후퇴", "x"), (GameKey.Hold, "자리 지키기", "h"), (GameKey.Faster,
 "게임 빠르게", "equals"), (GameKey.Slower, "게임 느리게", "minus"),
            (GameKey.IdleProducer, "노는 생산 건물", "period"),
            (GameKey.Farm, "밭", "f"), (GameKey.LumberCamp, "벌목장", "j"), (GameKey.Quarry, "채석장", "k"), (GameKey.Lodge, "숙소", "l"),
            (GameKey.Barracks, "병영", "b"), (GameKey.Stable, "기마병영", "m"), (GameKey.Storehouse, "저장소", "v"), (GameKey.CommandCenter, "사령부", "c"),
            (GameKey.Fortress, "산성", "g"), (GameKey.PlainFort, "평야 성채", "h"),
            (GameKey.DirtRoad, "흙길", "r"), (GameKey.PavedRoad, "돌길", "t"), (GameKey.Bridge, "다리", "n"),
        };

        static readonly string[] Defaults = new string[Count];
        static readonly string[] Names = new string[Count];

        static KeyMap()
        {
            foreach (var (key, name, def) in Named) { Names[(int)key] = name; Defaults[(int)key] = def; }
            for (int i = 0; i < 9; i++)
            {
                Names[(int)GameKey.Squad1 + i] = $"{i + 1}번 부대"; Defaults[(int)GameKey.Squad1 + i] = $"f{i + 1}";
                Names[(int)GameKey.Scout1 + i] = $"특수 {i + 1}"; Defaults[(int)GameKey.Scout1 + i] = $"{i + 1}";
            }
        }

        /// <summary>바꿀 수 없는 키와 하는 일. 숫자는 Ctrl+숫자로 지정한 무리 고르기라 특수 칸(같은 숫자를 먼저 받음)에만 쓸 수 있다.</summary>
        static readonly Dictionary<string, string> Fixed = new Dictionary<string, string>
        {
            ["escape"] = "취소·메뉴", ["space"] = "경고 자리로", ["p"] = "부대 프리셋", ["backquote"] = "특수 칸", ["pause"] = "일시정지",
            ["leftArrow"] = "화면 이동", ["rightArrow"] = "화면 이동", ["upArrow"] = "화면 이동", ["downArrow"] = "화면 이동",
            ["numpadPlus"] = "게임 빠르게", ["numpadMinus"] = "게임 느리게",
            ["leftShift"] = "함께 누르는 키", ["rightShift"] = "함께 누르는 키", ["leftCtrl"] = "함께 누르는 키", ["rightCtrl"] = "함께 누르는 키",
            ["leftAlt"] = "함께 누르는 키", ["rightAlt"] = "함께 누르는 키", ["leftMeta"] = "윈도우 키", ["rightMeta"] = "윈도우 키",
        };

        /// <summary>병력을 골랐을 때만 듣는 바꿀 수 없는 키 (건설 판에서는 써도 된다).</summary>
        static readonly Dictionary<string, string> FixedUnit = new Dictionary<string, string> { ["a"] = "공격 이동", ["s"] = "정지", ["o"] = "보급 경로" };

        /// <summary>건물을 골랐을 때 듣는 바꿀 수 없는 키 (연구·증설). 늘 듣는 키(부대·속도)와만 부딪친다.</summary>
        static readonly Dictionary<string, string> FixedBuilding = new Dictionary<string, string> { ["q"] = "연구", ["w"] = "연구", ["e"] = "연구", ["u"] = "증설" };

        readonly string[] _keys = (string[])Defaults.Clone();

        public string this[GameKey key] => _keys[(int)key];
        public static string NameOf(GameKey key)
            => key >= GameKey.Scout1 && key < GameKey.Scout1 + 9 ? Lang.F($"특수 {key - GameKey.Scout1 + 1}")
                : key >= GameKey.Squad1 && key < GameKey.Squad1 + 9 ? Lang.F($"{key - GameKey.Squad1 + 1}번 부대")
                : Lang.T(Names[(int)key]);
        public static string DefaultOf(GameKey key) => Defaults[(int)key];

        public static When WhenOf(GameKey key)
            => key >= GameKey.Farm ? When.Build
                : key >= GameKey.Scout1 ? When.Scout
                : key >= GameKey.Faster ? When.Always
                : When.Unit;

        /// <summary>두 곳의 키가 함께 눌릴 수 있는지.</summary>
        public static bool Overlaps(GameKey a, GameKey b)
        {
            When x = WhenOf(a), y = WhenOf(b);
            return x == y || x == When.Always || y == When.Always || (x != When.Build && y != When.Build);
        }

        /// <summary>이 키를 여기에 쓸 수 없는 까닭 (쓸 수 있으면 null).</summary>
        public static string Refusal(GameKey target, string key)
        {
            if (Fixed.TryGetValue(key, out var use)) return use;
            var when = WhenOf(target);
            if (key.Length == 1 && char.IsDigit(key[0])) return when == When.Scout && key != "0" ? null : Lang.T("숫자 무리 고르기");
            if (when != When.Build && FixedUnit.TryGetValue(key, out use)) return use;
            if (when == When.Always && FixedBuilding.TryGetValue(key, out use)) return use;
            return null;
        }

        /// <summary>
        /// 키를 바꾼다. 바꿀 수 없는 키면 그대로 두고 false. 함께 눌릴 수 있는 다른 곳에서 쓰던 키면 그곳을 비우고 message 로 알린다.
        /// </summary>
        public bool Bind(GameKey target, string key, out string message)
        {
            if (string.IsNullOrEmpty(key)) { message = null; return false; }
            if (Refusal(target, key) is { } use)
            {
                message = Lang.F($"{Label(key)} 는 '{Lang.T(use)}' 에 쓰는 키라 바꿀 수 없습니다");
                return false;
            }
            var cleared = new List<string>();
            for (int i = 0; i < Count; i++)
            {
                if (i == (int)target || _keys[i] != key || !Overlaps(target, (GameKey)i)) continue;
                _keys[i] = "";
                cleared.Add(NameOf((GameKey)i));
            }
            _keys[(int)target] = key;
            message = cleared.Count > 0 ? Lang.F($"{Label(key)} 를 쓰던 '{string.Join("', '", cleared)}' 의 키를 비웠습니다. 새 키를 정해 주세요") : $"{NameOf(target)} → {Label(key)}";
            return true;
        }

        public void Reset() => Array.Copy(Defaults, _keys, Count);

        /// <summary>기본값과 다른 것만 "이름=키;이름=키" 로 적는다.</summary>
        public string Serialize()
            => string.Join(";", Enumerable.Range(0, Count).Where(i => _keys[i] != Defaults[i]).Select(i => $"{(GameKey)i}={_keys[i]}"));

        /// <summary>저장 글을 읽는다. 모르는 이름, 쓸 수 없는 키, 앞에 나온 키와 겹치는 것은 건너뛴다 (파일이 깨져도 게임은 된다).</summary>
        public static KeyMap Parse(string text)
        {
            var map = new KeyMap();
            var read = new List<(GameKey Key, string Value)>();
            foreach (var part in (text ?? "").Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0 || !Enum.TryParse(part.Substring(0, eq), out GameKey key) || !Enum.IsDefined(typeof(GameKey), key)) continue;
                string value = part.Substring(eq + 1);
                if (value != "" && Refusal(key, value) != null) continue;
                if (read.Any(r => r.Key == key || (value != "" && r.Value == value && Overlaps(r.Key, key)))) continue;
                read.Add((key, value));
            }
            foreach (var (key, value) in read) map._keys[(int)key] = value;
            // 읽은 키와 겹치는 기본값은 비운다 (읽은 쪽이 플레이어의 뜻)
            for (int i = 0; i < Count; i++)
                if (!read.Any(r => (int)r.Key == i) && read.Any(r => r.Value != "" && r.Value == map._keys[i] && Overlaps(r.Key, (GameKey)i))) map._keys[i] = "";
            return map;
        }

        static readonly Dictionary<string, string> Labels = new Dictionary<string, string>
        {
            ["equals"] = "+", ["minus"] = "-", ["leftBracket"] = "[", ["rightBracket"] = "]", ["semicolon"] = ";", ["quote"] = "'", ["comma"] = ",",
            ["period"] = ".", ["slash"] = "/", ["backslash"] = "\\", ["backquote"] = "`", ["space"] = "Space", ["enter"] = "Enter", ["tab"] = "Tab",
            ["capsLock"] = "Caps", ["backspace"] = "Back", ["insert"] = "Ins", ["delete"] = "Del", ["home"] = "Home", ["end"] = "End",
            ["pageUp"] = "PgUp", ["pageDown"] = "PgDn", ["escape"] = "ESC", ["pause"] = "Pause", ["leftArrow"] = "←", ["rightArrow"] = "→",
            ["upArrow"] = "↑", ["downArrow"] = "↓", ["leftShift"] = "Shift", ["rightShift"] = "Shift", ["leftCtrl"] = "Ctrl", ["rightCtrl"] = "Ctrl",
            ["leftAlt"] = "Alt", ["rightAlt"] = "Alt", ["numpadPlus"] = "숫자판 +", ["numpadMinus"] = "숫자판 -", ["numpadMultiply"] = "숫자판 *",
            ["numpadDivide"] = "숫자판 /", ["numpadPeriod"] = "숫자판 .", ["numpadEnter"] = "숫자판 Enter",
        };

        /// <summary>화면에 보이는 키 이름 (정하지 않았으면 "없음").</summary>
        public static string Label(string key)
            => string.IsNullOrEmpty(key) ? Lang.T("없음")
                : Labels.TryGetValue(key, out var label) ? Lang.T(label)
                : key.StartsWith("numpad") ? Lang.T("숫자판 ") + key.Substring(6)
                : key.ToUpperInvariant();
    }
}
