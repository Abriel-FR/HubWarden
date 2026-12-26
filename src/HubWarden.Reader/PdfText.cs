using System.Runtime.InteropServices;
using System.Text;
using HubWarden.Core.Documents;
using HubWarden.Modules.Disk.Reading;

namespace HubWarden.Reader;

/// <summary>
/// Text of a PDF through the filter built into Windows, the one Windows Search uses: kept up to date by Windows Update,
/// and no PDF library to ship. It only extracts text and never runs the scripts of the file.
/// </summary>
internal static unsafe partial class PdfText
{
    private const uint InProcess = 1;
    private const uint InitFlags = 0x1 | 0x2 | 0x4 | 0x8 | 0x10; // Paragraphs, line breaks, hyphens, index attributes.
    private const uint TextChunk = 0x1;
    private const int MaxChunks = 5000;
    private const int BufferLength = 4096;

    private const int NoMoreEmbedding = unchecked((int)0x80041707);
    private const int NoMoreLink = unchecked((int)0x80041708);
    private const int NeedsPassword = unchecked((int)0x8004170B);
    private const int LastText = 0x00041709;

    public static DocumentText Read(byte[] content)
    {
        Check(CoInitializeEx(null, 0));
        var clsid = new Guid("6C337B26-3E38-4F98-813B-FBA18BAB64F5"); // Windows' own PDF filter, never the one of another program.
        var filterId = new Guid("89BCB740-6119-101A-BCB7-00DD010655AF");
        void* filter;
        Check(CoCreateInstance(&clsid, null, InProcess, &filterId, &filter));

        void* stream;
        fixed (byte* bytes = content)
        {
            stream = SHCreateMemStream(bytes, (uint)content.Length);
        }

        var opened = Open(filter, stream);
        if (opened < 0)
        {
            // Any PDF with a password has this entry, in clear.
            var isProtected = opened == NeedsPassword || content.AsSpan().IndexOf("/Encrypt"u8) >= 0;
            return DocumentText.Without(isProtected ? DocumentStatus.Protected : DocumentStatus.Damaged);
        }

        return DocumentParser.Finish(ReadChunks(filter));

        // The process ends here: nothing is released.
    }

    private static int Open(void* filter, void* stream)
    {
        var initializeId = new Guid("B824B49D-22AC-4161-AC8A-9916E8FA3F7F"); // IInitializeWithStream
        void* initialize;
        var result = ((delegate* unmanaged<void*, Guid*, void**, int>)Method(filter, 0))(filter, &initializeId, &initialize);
        if (result >= 0)
        {
            result = ((delegate* unmanaged<void*, void*, uint, int>)Method(initialize, 3))(initialize, stream, 0);
        }

        uint flags;
        return result < 0 ? result : ((delegate* unmanaged<void*, uint, uint, void*, uint*, int>)Method(filter, 3))(filter, InitFlags, 0, null, &flags);
    }

    private static string ReadChunks(void* filter)
    {
        var getChunk = (delegate* unmanaged<void*, void*, int>)Method(filter, 4);
        var getText = (delegate* unmanaged<void*, uint*, char*, int>)Method(filter, 5);
        var text = new StringBuilder();
        var chunk = stackalloc byte[256]; // STAT_CHUNK, larger than needed. Its flags are the third field.
        var buffer = stackalloc char[BufferLength + 1];
        for (var i = 0; i < MaxChunks && text.Length < DocumentFormats.MaxTextLength; i++)
        {
            var result = getChunk(filter, chunk);
            if (result is NoMoreEmbedding or NoMoreLink)
            {
                continue;
            }

            if (result < 0)
            {
                break; // End of the document, or a damaged part: what was read may be enough.
            }

            if ((*(uint*)(chunk + 8) & TextChunk) == 0)
            {
                continue;
            }

            while (text.Length < DocumentFormats.MaxTextLength)
            {
                uint length = BufferLength;
                result = getText(filter, &length, buffer);
                if (result < 0)
                {
                    break;
                }

                text.Append(buffer, (int)Math.Min(length, BufferLength));
                if (result == LastText || length == 0)
                {
                    break;
                }
            }

            text.Append('\n');
        }

        return text.ToString();
    }

    private static void* Method(void* instance, int index) => (*(void***)instance)[index];

    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CoInitializeEx(void* reserved, uint mode);

    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CoCreateInstance(Guid* clsid, void* outer, uint context, Guid* interfaceId, void** instance);

    [LibraryImport("shlwapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void* SHCreateMemStream(byte* content, uint length);
}
