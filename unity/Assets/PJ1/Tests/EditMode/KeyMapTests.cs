using System;
using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;

namespace PJ1.Tests
{
    /// <summary>키 설정 규칙 (설계 13-21): 기본 키, 겹침, 바꿀 수 없는 키, 저장 글, 화면 글.</summary>
    public class KeyMapTests
    {
        static readonly GameKey[] All = (GameKey[])Enum.GetValues(typeof(GameKey));

        [Test]
        public void 기본_키는_모두_정해져_있고_서로_부딪치지_않는다()
        {
            var map = new KeyMap();
            foreach (var a in All)
            {
                Assert.That(map[a], Is.Not.Empty, a.ToString());
                Assert.That(KeyMap.NameOf(a), Is.Not.Empty, a.ToString());
                Assert.That(KeyMap.Refusal(a, map[a]), Is.Null, $"{a} 기본 키는 쓸 수 있는 키");
                foreach (var b in All)
                    if (a != b && KeyMap.Overlaps(a, b)) Assert.That(map[a], Is.Not.EqualTo(map[b]), $"{a} 와 {b}");
            }
            Assert.That(map.Serialize(), Is.Empty, "바꾼 것이 없으면 저장할 것도 없음");
        }

        [Test]
        public void 같은_키를_두_곳에_쓰면_먼저_쓰던_곳을_비우고_알린다()
        {
            var map = new KeyMap();
            Assert.That(map.Bind(GameKey.Farm, "b", out var message), Is.True);
            Assert.That(map[GameKey.Farm], Is.EqualTo("b"));
            Assert.That(map[GameKey.Barracks], Is.Empty, "먼저 쓰던 병영은 비움");
            Assert.That(message, Does.Contain("병영"));

            Assert.That(map.Bind(GameKey.Skill1, "f3", out message), Is.True);
            Assert.That(map[GameKey.Squad3], Is.Empty, "부대 키는 늘 들으므로 스킬과도 부딪침");
            Assert.That(message, Does.Contain("3번 부대"));
        }

        [Test]
        public void 함께_눌리지_않는_곳은_같은_키를_쓸_수_있다()
        {
            var map = new KeyMap();
            Assert.That(map[GameKey.Skill4], Is.EqualTo(map[GameKey.DirtRoad]), "기본값부터 R 을 함께 씀");
            Assert.That(map.Bind(GameKey.Skill1, "f", out _), Is.True);
            Assert.That(map[GameKey.Farm], Is.EqualTo("f"), "스킬(병력 선택)과 밭(건설 판)은 함께 눌리지 않음");
        }

        [Test]
        public void 바꿀_수_없는_키는_거절하고_그대로_둔다()
        {
            var map = new KeyMap();
            foreach (var (key, name) in new[] { (GameKey.Farm, "escape"), (GameKey.Farm, "p"), (GameKey.Skill1, "a"), (GameKey.Skill1, "5"),
                         (GameKey.Squad1, "q"), (GameKey.Scout1, "s"), (GameKey.Faster, "leftShift"), (GameKey.Farm, "upArrow") })
            {
                string before = map[key];
                Assert.That(map.Bind(key, name, out var message), Is.False, $"{key} ← {name}");
                Assert.That(map[key], Is.EqualTo(before));
                Assert.That(message, Is.Not.Empty);
            }
            Assert.That(map.Bind(GameKey.Farm, "a", out _), Is.True, "건설 판에서는 A 를 써도 됨 (병력을 골랐을 때만 공격 이동)");
            Assert.That(map.Bind(GameKey.Scout1, "2", out _), Is.True, "특수 칸은 숫자를 쓸 수 있음");
            Assert.That(map[GameKey.Scout2], Is.Empty);
        }

        [Test]
        public void 저장한_글을_읽으면_같은_설정이고_깨진_글도_읽힌다()
        {
            var map = new KeyMap();
            map.Bind(GameKey.Farm, "b", out _);
            map.Bind(GameKey.Faster, "pageUp", out _);
            map.Bind(GameKey.Squad1, "tab", out _);
            var read = KeyMap.Parse(map.Serialize());
            foreach (var k in All) Assert.That(read[k], Is.EqualTo(map[k]), k.ToString());

            var broken = KeyMap.Parse("Farm=b;없는것=q;Skill1=a;99=z;;Lodge=b;Quarry");
            Assert.That(broken[GameKey.Farm], Is.EqualTo("b"));
            Assert.That(broken[GameKey.Barracks], Is.Empty, "읽은 키와 겹치는 기본값은 비움");
            Assert.That(broken[GameKey.Skill1], Is.EqualTo("q"), "쓸 수 없는 키는 건너뜀");
            Assert.That(broken[GameKey.Lodge], Is.EqualTo("l"), "앞에 나온 키와 겹치면 건너뜀");
            Assert.That(KeyMap.Parse(null).Serialize(), Is.Empty);

            map.Reset();
            Assert.That(map.Serialize(), Is.Empty);
        }

        [Test]
        public void 화면_글은_바뀐_키로_보인다()
        {
            var map = new KeyMap();
            Assert.That(KeyBindings.SquadName(map, 2), Is.EqualTo("F3"));
            map.Bind(GameKey.Squad3, "tab", out _);
            Assert.That(KeyBindings.SquadName(map, 2), Is.EqualTo("Tab"));
            map.Bind(GameKey.Squad4, "tab", out _);
            Assert.That(KeyBindings.SquadName(map, 2), Is.EqualTo("3번"), "키가 없으면 번호로");
            Assert.That(KeyMap.Label(""), Is.EqualTo("없음"));
            Assert.That(KeyMap.Label("equals"), Is.EqualTo("+"));
            Assert.That(KeyMap.Label("numpad1"), Is.EqualTo("숫자판 1"));

            Assert.That(FirstGameGuide.Text(GuideTask.Farm).How, Does.Contain("밭(F)"));
            Assert.That(FirstGameGuide.Text(GuideTask.Farm, k => k == BuildingKind.Farm ? "Z" : "?").How, Does.Contain("밭(Z)"));
            Assert.That(FirstGameGuide.Text(GuideTask.Formation, null, "Tab").How, Does.StartWith("Tab"));
        }

        [Test]
        public void 건설_판의_건물마다_바꿀_키가_있다()
        {
            foreach (var kind in new[] { BuildingKind.Farm, BuildingKind.LumberCamp, BuildingKind.Quarry, BuildingKind.Lodge, BuildingKind.Barracks, BuildingKind.Stable,
                         BuildingKind.Storehouse, BuildingKind.CommandCenter, BuildingKind.Fortress, BuildingKind.PlainFort, BuildingKind.Bridge })
                Assert.That(KeyBindings.BuildKey(kind), Is.Not.Null, kind.ToString());
        }
    }
}
