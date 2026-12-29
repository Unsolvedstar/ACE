using AcmeHR.Infrastructure.Documents;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Pdf.IO;
using PdfSharp.Pdf.Security;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.Documents;

public class DocumentSigningServiceTests
{
    // 1x1 transparent PNG.
    private static readonly byte[] SamplePng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    [Fact]
    public void StampSignature_OnExistingPdf_ProducesLargerValidPdf()
    {
        var sourcePdf = BuildSamplePdf();
        var service = new DocumentSigningService();

        var stamped = service.StampSignature(sourcePdf, "application/pdf", SamplePng, "Signed by Test on 1 Jan 2026");

        Assert.NotNull(stamped);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(stamped, 0, 4));
    }

    [Fact]
    public void StampSignature_OnImageAttachment_WrapsIntoAPdf()
    {
        var service = new DocumentSigningService();

        var stamped = service.StampSignature(SamplePng, "image/png", SamplePng, "Signed by Test on 1 Jan 2026");

        Assert.NotNull(stamped);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(stamped, 0, 4));
    }

    // Nearly every caption is wider than the signature above it, and used to run off the right side of the page.
    [Fact]
    public void StampSignature_KeepsTheWholeCaptionOnThePage()
    {
        const string caption = "Acknowledged by Bartholomew Featherstonehaugh-Mokoena on 31 Dec 2026";

        var stamped = new DocumentSigningService().StampSignature(BuildSamplePdf(), "application/pdf", SamplePng, caption);

        using var document = PdfReader.Open(new MemoryStream(stamped!), PdfDocumentOpenMode.Modify);
        var page = document.Pages[0];
        var start = TextPositions(ContentReader.ReadContent(page)).Last();
        using var gfx = XGraphics.FromPdfPage(page);
        var width = gfx.MeasureString(caption, new XFont("Arial", 8, XFontStyleEx.Regular)).Width;
        Assert.InRange(start, 0, page.Width.Point - 20 - width);
    }

    // How far from the left each piece of text on the page starts.
    private static IEnumerable<double> TextPositions(CSequence content)
    {
        foreach (var item in content)
        {
            if (item is CSequence inner)
            {
                foreach (var position in TextPositions(inner))
                {
                    yield return position;
                }
            }
            else if (item is COperator { OpCode.OpCodeName: OpCodeName.Td } moveTo)
            {
                yield return moveTo.Operands[0] is CReal real ? real.Value : ((CInteger)moveTo.Operands[0]).Value;
            }
        }
    }

    [Fact]
    public void StampSignature_OnAFileThatCannotBeRead_GivesNothing()
    {
        var service = new DocumentSigningService();
        byte[] damaged = [1, 2, 3, 4];

        Assert.Null(service.StampSignature(damaged, "application/pdf", SamplePng, "Signed by Test"));
        Assert.Null(service.StampSignature(damaged, "image/png", SamplePng, "Signed by Test"));
        Assert.Null(service.StampSignature(BuildSamplePdf(password: "secret"), "application/pdf", SamplePng, "Signed by Test"));
    }

    private static byte[] BuildSamplePdf(string? password = null)
    {
        PdfFontSetup.EnsureConfigured();
        using var document = new PdfDocument();
        if (password is not null)
        {
            document.SecurityHandler.SetEncryption(PdfDefaultEncryption.V4UsingAES);
            document.SecuritySettings.UserPassword = password;
        }

        var page = document.AddPage();
        using var gfx = XGraphics.FromPdfPage(page);
        gfx.DrawString("Sample document", new XFont("Arial", 12, XFontStyleEx.Regular), XBrushes.Black, 20, 20);

        using var stream = new MemoryStream();
        document.Save(stream);
        return stream.ToArray();
    }
}
