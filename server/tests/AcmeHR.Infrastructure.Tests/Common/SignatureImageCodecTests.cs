using System.Buffers.Binary;
using AcmeHR.Application.Common;

namespace AcmeHR.Infrastructure.Tests.Common;

// A signature is kept and drawn into every document its owner signs, so one that isn't a picture would make all of
// those fail from then on.
public class SignatureImageCodecTests
{
    private const string OnePixelPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

    [Fact]
    public void Decode_ReadsAPngWithOrWithoutTheDataUriPrefix()
    {
        var expected = Convert.FromBase64String(OnePixelPng);

        Assert.Equal(expected, SignatureImageCodec.Decode(OnePixelPng));
        Assert.Equal(expected, SignatureImageCodec.Decode("data:image/png;base64," + OnePixelPng));
    }

    public static TheoryData<string, byte[]> UnusablePictures()
    {
        var png = Convert.FromBase64String(OnePixelPng);
        var huge = png.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(huge.AsSpan(16), 60_000);
        var withoutHeight = png.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(withoutHeight.AsSpan(20), 0);

        return new TheoryData<string, byte[]>
        {
            { "nothing", [] },
            { "something else", [1, 2, 3, 4] },
            { "a JPEG", [0xFF, 0xD8, 0xFF, 0xE0, .. new byte[100], 0xFF, 0xD9] },
            { "cut off while it was sent", png[..^10] },
            { "60,000 pixels wide", huge },
            { "without a height", withoutHeight },
        };
    }

    [Theory]
    [MemberData(nameof(UnusablePictures))]
    public void Decode_RefusesAnythingThatCannotBeDrawn(string what, byte[] image)
    {
        _ = what;
        Assert.Throws<FormatException>(() => SignatureImageCodec.Decode(Convert.ToBase64String(image)));
    }

    [Fact]
    public void Decode_RefusesTextThatIsNoBase64()
    {
        Assert.Throws<FormatException>(() => SignatureImageCodec.Decode("data:image/png;base64,%%%"));
    }
}
