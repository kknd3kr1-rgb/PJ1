using System.Numerics;
using System.Security.Cryptography;
using PJ1.Core;

namespace PJ1.Core.Tests;

/// <summary>
/// 맵 생성 속도를 고쳐도 같은 시드의 결과 맵(지형 종류·산 높이)이 한 칸도 바뀌지 않는지 확인한다.
/// 기대값은 속도 개선 전 코드로 만든 맵의 해시다. 맵 생성 규칙을 일부러 바꿨다면 새 값으로 갱신한다.
/// </summary>
public class MapGeneratorRegressionTests
{
    private static string Hash(TerrainMap map)
    {
        var bytes = new byte[map.Width * map.Height * 2];
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                int i = (y * map.Width + x) * 2;
                bytes[i] = (byte)map[x, y];
                bytes[i + 1] = (byte)map.MountainLevelAt(x, y);
            }
        return Convert.ToHexString(SHA256.HashData(bytes))[..16];
    }

    /// <summary>게임과 같은 512칸 큰 맵 (팀 4개 시작 평지).</summary>
    private static MapGenOptions Large(int seed) => new()
    {
        Width = 512, Height = 512, Seed = seed, MountainStepCells = 3,
        FlatZones = new[] { (new Vector2(-300, 0), 60f), (new Vector2(300, 0), 60f), (new Vector2(0, -300), 60f), (new Vector2(0, 300), 60f) },
    };

    /// <summary>작은 기본 맵.</summary>
    private static MapGenOptions Small(int seed) => new()
    {
        Seed = seed, FlatZones = new[] { (new Vector2(-36, -18), 14f), (new Vector2(32, 12), 14f) },
    };

    [Theory]
    [InlineData(12345, "AC40ADE960D2D2C7")]
    [InlineData(19435242, "F0472A30505D186C")]
    [InlineData(7, "4BEAA69109A1E702")]
    public void 큰_맵은_같은_시드면_예전과_같다(int seed, string expected)
        => Assert.Equal(expected, Hash(MapGenerator.Generate(Large(seed))));

    [Theory]
    [InlineData(1, "6B3458ED953A4DEC")]
    [InlineData(2, "74DD0C9F75EF14B2")]
    [InlineData(3, "89ADC613330C6DBF")]
    [InlineData(4, "8554612FA2000E2E")]
    [InlineData(5, "23B2E63AFCB469C9")]
    public void 작은_맵은_같은_시드면_예전과_같다(int seed, string expected)
        => Assert.Equal(expected, Hash(MapGenerator.Generate(Small(seed))));
}
