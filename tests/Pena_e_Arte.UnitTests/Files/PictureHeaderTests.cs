using FluentAssertions;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.UnitTests.Files;

/// <summary>SUPPORT-ASSISTANT 17.3: what a file really is, from its own first bytes.</summary>
public class PictureHeaderTests
{
    public static TheoryData<string, byte[], string> Pictures => new()
    {
        { "png", TestPictures.Png(1200, 800), "image/png" },
        { "jpeg", TestPictures.Jpeg(1200, 800), "image/jpeg" },
        { "jpeg with a camera's details", TestPictures.Jpeg(1200, 800, note: 30_000), "image/jpeg" },
        { "webp", TestPictures.WebP(1200, 800), "image/webp" },
        { "webp without loss", TestPictures.WebP(1200, 800, "VP8L"), "image/webp" },
        { "webp with extras", TestPictures.WebP(1200, 800, "VP8X"), "image/webp" },
    };

    [Theory]
    [MemberData(nameof(Pictures))]
    public void APicture_SaysItsKindAndSize(string what, byte[] file, string mediaType) =>
        PictureHeader.Read(file).Should().Be(new PictureHeader(mediaType, 1200, 800), what);

    [Fact]
    public void AnythingElse_IsNoPicture()
    {
        byte[] png = TestPictures.Png(1200, 800), jpeg = TestPictures.Jpeg(1200, 800), webp = TestPictures.WebP(1200, 800);
        Dictionary<string, byte[]> files = new()
        {
            ["nothing"] = [],
            ["a page"] = "<html><script>alert(1)</script></html>"u8.ToArray(),
            ["an svg"] = "<svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'></svg>"u8.ToArray(),
            ["a pdf"] = "%PDF-1.7 and then a good number of other bytes"u8.ToArray(),
            ["a gif"] = "GIF89a and then a good number of other bytes"u8.ToArray(),
            ["a png cut before its size"] = png[..20],
            ["a png without a size"] = TestPictures.Png(0, 800),
            ["a png whose size is out of bounds"] = TestPictures.Png(-1, 800),
            ["a jpeg cut before its size"] = jpeg[..10],
            ["a jpeg whose picture starts without a size"] = [0xFF, 0xD8, 0xFF, 0xDA, 0, 2, 0, 0, 0, 0, 0, 0],
            ["a jpeg with a part that has no length"] = [0xFF, 0xD8, 0xFF, 0xFE, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            ["a webp cut before its size"] = webp[..25],
            ["a webp of a kind nobody knows"] = TestPictures.WebP(10, 10, "VP9 "),
            ["a sound in the same kind of box"] = "RIFF....WAVEfmt and then a good number of other bytes"u8.ToArray(),
        };
        foreach ((string what, byte[] file) in files) PictureHeader.Read(file).Should().BeNull(what);
    }

    /// <summary>The file comes from somebody's browser: whatever is in it, reading never fails.</summary>
    [Fact]
    public void NoBytes_EverBreakIt()
    {
        Random random = new(24_12);
        byte[][] starts = [[], [0xFF, 0xD8], TestPictures.Png(9, 9)[..16], TestPictures.WebP(9, 9)[..16], TestPictures.Jpeg(9, 9)[..8]];
        for (int i = 0; i < 20_000; i++)
        {
            byte[] tail = new byte[random.Next(0, 80)];
            random.NextBytes(tail);
            byte[] file = [.. starts[i % starts.Length], .. tail];
            FluentActions.Invoking(() => PictureHeader.Read(file)).Should().NotThrow();
        }
    }
}
