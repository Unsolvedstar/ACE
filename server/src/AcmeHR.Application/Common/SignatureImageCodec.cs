using System.Buffers.Binary;

namespace AcmeHR.Application.Common;

/// <summary>
/// Signatures travel over the wire as PNG data URIs (what a &lt;canvas&gt;
/// signature pad exports) and are stored in the database as raw bytes.
/// </summary>
public static class SignatureImageCodec
{
    private const string DataUriPrefix = "base64,";

    // Far more than a signature pad exports, and still little enough to draw into a document.
    private const uint MaxSidePixels = 5_000;

    /// <summary>
    /// Reads a signature sent by a client. A stored signature ends up in PDF documents, and one that
    /// isn't a picture would make every one of those fail, so it is turned away here.
    /// </summary>
    /// <exception cref="FormatException">The text isn't a complete PNG picture of a sensible size.</exception>
    public static byte[] Decode(string signaturePngBase64)
    {
        var index = signaturePngBase64.IndexOf(DataUriPrefix, StringComparison.Ordinal);
        var raw = index >= 0 ? signaturePngBase64[(index + DataUriPrefix.Length)..] : signaturePngBase64;
        var image = Convert.FromBase64String(raw);

        return IsUsablePng(image) ? image : throw new FormatException("The signature is not a usable PNG picture.");
    }

    public static string Encode(byte[] signatureImageData) =>
        $"data:image/png;base64,{Convert.ToBase64String(signatureImageData)}";

    // Every PNG starts with the same eight bytes and an IHDR chunk, which holds the width and height,
    // and ends with an empty IEND chunk. One that was cut off doesn't have that.
    private static bool IsUsablePng(ReadOnlySpan<byte> image)
    {
        ReadOnlySpan<byte> start = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52];
        ReadOnlySpan<byte> end = [0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82];

        if (image.Length < start.Length + 8 + end.Length || !image.StartsWith(start) || !image.EndsWith(end))
        {
            return false;
        }

        var width = BinaryPrimitives.ReadUInt32BigEndian(image[start.Length..]);
        var height = BinaryPrimitives.ReadUInt32BigEndian(image[(start.Length + 4)..]);
        return width is > 0 and <= MaxSidePixels && height is > 0 and <= MaxSidePixels;
    }
}
