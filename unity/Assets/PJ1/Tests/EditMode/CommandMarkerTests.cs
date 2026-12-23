using NUnit.Framework;
using PJ1.Presentation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>명령 고리 (행군과 뛰기, docs/game-design.md 12장): 한 번 = 한 겹, 같은 곳 두 번 = 두 겹.</summary>
    public class CommandMarkerTests
    {
        [Test]
        public void 뛰기_고리는_끝까지_두_겹이다()
        {
            foreach (float t in new[] { 0f, 0.3f, 0.6f, 0.95f })
            {
                var (outer, inner) = CommandMarkers.RingRadii(t, sprint: true);
                Assert.That(inner, Is.GreaterThan(0f).And.LessThan(outer), "t " + t);
            }
            Assert.That(CommandMarkers.RingRadii(0.6f, sprint: false).Inner, Is.EqualTo(0f), "행군은 한 겹");
        }

        [Test]
        public void 두_번째_클릭은_방금_고리만_뛰기로_바꾼다()
        {
            var go = new GameObject("명령 표시 시험");
            try
            {
                float now = 10f;
                var marks = go.AddComponent<CommandMarkers>();
                marks.Clock = () => now;
                Assert.IsFalse(marks.MarkSprint(), "명령이 없음");
                marks.Add(new float2(3f, 4f), CommandMarkKind.Move, null);
                Assert.IsFalse(marks.LastSprint);
                now = 10.3f;
                Assert.IsTrue(marks.MarkSprint());
                Assert.IsTrue(marks.LastSprint);
                Assert.That(marks.LastTarget, Is.EqualTo(new float2(3f, 4f)));
                marks.Add(new float2(8f, 0f), CommandMarkKind.AttackMove, null);
                Assert.IsFalse(marks.LastSprint, "새 명령은 다시 한 겹");
                now = 11.2f;
                Assert.IsFalse(marks.MarkSprint(), "오래된 고리");
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
