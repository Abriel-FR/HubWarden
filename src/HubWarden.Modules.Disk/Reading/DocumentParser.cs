using System.IO.Compression;
using System.Text;
using System.Xml;
using HubWarden.Core.Documents;

namespace HubWarden.Modules.Disk.Reading;

/// <summary>
/// Reads the start of the text of Word, OpenDocument and plain text files. Runs inside the isolated reader.
/// The files are not trusted: sizes are limited, and no link, macro, embedded object or DTD is ever followed.
/// </summary>
public static class DocumentParser
{
    // A small archive can unpack to gigabytes.
    private const int MaxXmlCharacters = 20_000_000;
    private const int MaxHeaders = 6;

    private static ReadOnlySpan<byte> OldOfficeMark => [0xD0, 0xCF, 0x11, 0xE0];

    public static DocumentText Read(DocumentFormat format, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        try
        {
            return format switch
            {
                DocumentFormat.Word => Word(content),
                DocumentFormat.OpenDocument => OpenDocument(content),
                DocumentFormat.PlainText => Finish(PlainText(content)),
                _ => throw new ArgumentOutOfRangeException(nameof(format)),
            };
        }
        catch (Exception e) when (e is InvalidDataException or XmlException or IOException or NotSupportedException)
        {
            return DocumentText.Without(DocumentStatus.Damaged);
        }
    }

    /// <summary>Tells a real text from the few signs left in a scan.</summary>
    public static DocumentText Finish(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var start = text.Length > DocumentFormats.MaxTextLength ? text[..DocumentFormats.MaxTextLength] : text;
        return start.Count(char.IsLetterOrDigit) < 10 ? DocumentText.Without(DocumentStatus.NoText) : new DocumentText(DocumentStatus.Read, start);
    }

    private static DocumentText Word(byte[] content)
    {
        // Word puts a document with a password in the old Office container.
        if (content.AsSpan().StartsWith(OldOfficeMark))
        {
            return DocumentText.Without(DocumentStatus.Protected);
        }

        using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
        var body = zip.GetEntry("word/document.xml") ?? throw new InvalidDataException();
        var text = new StringBuilder();

        // The letterhead is often in the page header.
        foreach (var header in zip.Entries.Where(e => e.FullName.StartsWith("word/header", StringComparison.Ordinal)).Take(MaxHeaders))
        {
            Append(header, text, "t");
        }

        Append(body, text, "t");
        return Finish(text.ToString());
    }

    private static DocumentText OpenDocument(byte[] content)
    {
        using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
        if (zip.GetEntry("META-INF/manifest.xml") is { } manifest && IsEncrypted(manifest))
        {
            return DocumentText.Without(DocumentStatus.Protected);
        }

        var text = new StringBuilder();
        Append(zip.GetEntry("content.xml") ?? throw new InvalidDataException(), text, null);
        return Finish(text.ToString());
    }

    private static bool IsEncrypted(ZipArchiveEntry manifest)
    {
        using var xml = Open(manifest);
        while (xml.Read())
        {
            if (xml is { NodeType: XmlNodeType.Element, LocalName: "encryption-data" })
            {
                return true;
            }
        }

        return false;
    }

    /// <param name="holder">Only the text directly in this element counts: Word also stores field codes. Null: all the text.</param>
    private static void Append(ZipArchiveEntry entry, StringBuilder text, string? holder)
    {
        using var xml = Open(entry);
        var element = string.Empty;
        while (text.Length < DocumentFormats.MaxTextLength && xml.Read())
        {
            switch (xml.NodeType)
            {
                case XmlNodeType.Element:
                    element = xml.LocalName;
                    if (element is "tab" or "br" or "s" or "line-break")
                    {
                        text.Append(' ');
                    }

                    break;
                case XmlNodeType.EndElement:
                    element = string.Empty;
                    if (xml.LocalName is "p" or "h")
                    {
                        text.Append('\n');
                    }

                    break;
                case XmlNodeType.Text or XmlNodeType.SignificantWhitespace when holder is null || element == holder:
                    text.Append(xml.Value);
                    break;
            }
        }
    }

    private static XmlReader Open(ZipArchiveEntry entry) => XmlReader.Create(entry.Open(), new XmlReaderSettings
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = MaxXmlCharacters,
        CloseInput = true,
    });

    private static string PlainText(byte[] content)
    {
        // The start is enough, and a character cut at the end does not matter.
        using var reader = new StreamReader(new MemoryStream(content), Guess(content));
        var buffer = new char[DocumentFormats.MaxTextLength];
        var text = new string(buffer, 0, reader.ReadBlock(buffer));
        return text.Contains('\0', StringComparison.Ordinal) ? string.Empty : text;
    }

    // A byte order mark, if any, wins over this guess.
    private static Encoding Guess(byte[] content)
    {
        try
        {
            _ = new UTF8Encoding(false, throwOnInvalidBytes: true).GetCharCount(content);
            return Encoding.UTF8;
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1;
        }
    }
}
