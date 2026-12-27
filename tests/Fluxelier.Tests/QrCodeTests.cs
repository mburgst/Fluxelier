using System.Security.Cryptography;
using System.Text;
using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

/// <summary>The expected codes come from python-qrcode 8, an independent encoder. All lengths from 1 to 213 were compared with it once.</summary>
public sealed class QrCodeTests
{
    private static string Cells(QrCode code) => string.Concat(Enumerable.Range(0, code.Size)
        .SelectMany(y => Enumerable.Range(0, code.Size).Select(x => code[x, y] ? '1' : '0')));

    [Fact]
    public void AShortLinkMatchesAnIndependentEncoder()
    {
        string[] expected =
        [
            "#######..#.##.#...#######", "#.....#..#...###..#.....#", "#.###.#.#..#..#.#.#.###.#", "#.###.#.#.#.##....#.###.#",
            "#.###.#.#.##.##...#.###.#", "#.....#.#.#..#.#..#.....#", "#######.#.#.#.#.#.#######", "........#..##..#.........",
            "#.#####..#...#.##.#####..", "##..#..##.#.###..#.....#.", "....#######....#..##.#.##", "###.#....####...#...#...#",
            "....#.#..#.###....###.###", "#.##.....#..#.#......#.#.", "#.#.#.#.#....###.#.#.#.##", "#...##..#..##.##.....#..#",
            "#...#.##..####..#####.#..", "........#.##..#.#...###..", "#######...#..##.#.#.#####", "#.....#.##.##..##...##...",
            "#.###.#.##..##.########..", "#.###.#.#####.###.###.###", "#.###.#.##....#..#....#.#", "#.....#...##..#.#.####..#",
            "#######.#..###.#.########"
        ];
        var code = QrCode.Encode("http://192.168.0.7:8765/#k", mask: 2);
        Assert.Equal(expected, Enumerable.Range(0, code.Size).Select(y =>
            string.Concat(Enumerable.Range(0, code.Size).Select(x => code[x, y] ? '#' : '.'))));
        // The border around it is light.
        Assert.False(code[-1, 0]);
        Assert.False(code[0, code.Size]);
    }

    [Theory]
    [InlineData("Fluxelier ", 21, 5, 57, "4387501673cf38791d5c0ff91c9dc301078fe10b20b0cc7e2e0e8934cfb81884")]
    [InlineData("http://192.168.178.23:8765/#kkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkk", 1, 0, 37, "973f02287fecbc4a0145987c912f182b7b07826319d0eac4f3f5a6a6e47af93e")]
    public void LargerCodesMatchAsWell(string text, int repeats, int mask, int size, string hash)
    {
        var code = QrCode.Encode(string.Concat(Enumerable.Repeat(text, repeats)), mask);
        Assert.Equal(size, code.Size);
        Assert.Equal(hash, Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(Cells(code)))));
    }

    [Fact]
    public void TheLengthIsLimited()
    {
        Assert.Equal(57, QrCode.Encode(new string('a', QrCode.MaximumBytes)).Size);
        Assert.Equal(21, QrCode.Encode("a").Size);
        Assert.Throws<ArgumentException>(() => QrCode.Encode(new string('a', QrCode.MaximumBytes + 1)));
        Assert.Throws<ArgumentException>(() => QrCode.Encode(""));
    }
}
