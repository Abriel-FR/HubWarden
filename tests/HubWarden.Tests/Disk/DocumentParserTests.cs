using System.IO.Compression;
using System.Text;
using HubWarden.Core.Documents;
using HubWarden.Modules.Disk.Reading;

namespace HubWarden.Tests.Disk;

public sealed class DocumentParserTests
{
    private const string W = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";

    private static byte[] Zip(params (string Name, string Text)[] entries)
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
        {
            foreach (var (name, text) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
        }

        return file.ToArray();
    }

    [Fact]
    public void Reads_a_word_document_with_its_header_but_not_its_field_codes()
    {
        var text = DocumentParser.Read(DocumentFormat.Word, Zip(
            ("word/document.xml", $"<w:document {W}><w:p><w:r><w:t>Facture</w:t></w:r><w:r><w:tab/><w:t>EDF</w:t></w:r></w:p><w:p><w:r><w:instrText>HYPERLINK x</w:instrText></w:r><w:r><w:t>12 août</w:t></w:r></w:p></w:document>"),
            ("word/header1.xml", $"<w:hdr {W}><w:p><w:r><w:t>Ma société</w:t></w:r></w:p></w:hdr>")));
        Assert.Equal(new DocumentText(DocumentStatus.Read, "Ma société\nFacture EDF\n12 août\n"), text);
    }

    [Fact]
    public void Reads_an_open_document()
    {
        var text = DocumentParser.Read(DocumentFormat.OpenDocument, Zip(("content.xml", "<o xmlns:text=\"t\"><text:h>Attestation</text:h><text:p>Je <text:span>soussigné</text:span> certifie</text:p></o>")));
        Assert.Equal("Attestation\nJe soussigné certifie\n", text.Text);
    }

    [Fact]
    public void Reads_plain_text_whatever_its_encoding()
    {
        Assert.Equal("Relevé de compte", DocumentParser.Read(DocumentFormat.PlainText, Encoding.UTF8.GetBytes("Relevé de compte")).Text);
        Assert.Equal("Relevé de compte", DocumentParser.Read(DocumentFormat.PlainText, Encoding.Latin1.GetBytes("Relevé de compte")).Text);
        Assert.Equal("Relevé de compte", DocumentParser.Read(DocumentFormat.PlainText, [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("Relevé de compte")]).Text);
        Assert.Equal(DocumentStatus.NoText, DocumentParser.Read(DocumentFormat.PlainText, new byte[5000]).Status);
    }

    [Fact]
    public void Keeps_only_the_start()
    {
        var text = DocumentParser.Read(DocumentFormat.PlainText, Encoding.UTF8.GetBytes(new string('a', 100_000)));
        Assert.Equal(DocumentFormats.MaxTextLength, text.Text.Length);
    }

    [Fact]
    public void Tells_a_document_with_a_password()
    {
        Assert.Equal(DocumentStatus.Protected, DocumentParser.Read(DocumentFormat.Word, [0xD0, 0xCF, 0x11, 0xE0, 0xA1]).Status);
        Assert.Equal(DocumentStatus.Protected, DocumentParser.Read(DocumentFormat.OpenDocument, Zip(
            ("META-INF/manifest.xml", "<m xmlns:x=\"x\"><x:encryption-data/></m>"), ("content.xml", "?"))).Status);
    }

    [Fact]
    public void Refuses_a_trapped_or_damaged_document()
    {
        // A DTD could read a file of the PC, or grow without end.
        const string Dtd = "<!DOCTYPE d [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><d><t>&x; some text to read</t></d>";
        Assert.Equal(DocumentStatus.Damaged, DocumentParser.Read(DocumentFormat.Word, Zip(("word/document.xml", Dtd))).Status);
        Assert.Equal(DocumentStatus.Damaged, DocumentParser.Read(DocumentFormat.Word, Zip(("other.xml", "<a/>"))).Status);
        Assert.Equal(DocumentStatus.Damaged, DocumentParser.Read(DocumentFormat.OpenDocument, "not a zip"u8.ToArray()).Status);
        Assert.Equal(DocumentStatus.Damaged, DocumentParser.Read(DocumentFormat.Word, Zip(("word/document.xml", $"<a>{new string(' ', 21_000_000)}</a>"))).Status);
    }
}
