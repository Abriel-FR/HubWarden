using System.Text;
using HubWarden.Core.Documents;
using HubWarden.Modules.Disk.Reading;

namespace HubWarden.Reader;

internal static class Program
{
    /// <summary>One argument, the format. The document comes in on the standard input, its text goes out on the standard output.</summary>
    private static int Main(string[] args)
    {
        if (args.Length != 1 || !Enum.TryParse<DocumentFormat>(args[0], out var format) || !Enum.IsDefined(format))
        {
            return (int)ReaderExitCode.InvalidArguments;
        }

        try
        {
            using var input = Console.OpenStandardInput();
            using var content = new MemoryStream();
            input.CopyTo(content);
            var bytes = content.ToArray();
            var result = format == DocumentFormat.Pdf ? PdfText.Read(bytes) : DocumentParser.Read(format, bytes);
            if (result.Status == DocumentStatus.Read)
            {
                using var output = Console.OpenStandardOutput();
                output.Write(Encoding.UTF8.GetBytes(result.Text));
            }

            return (int)(result.Status switch
            {
                DocumentStatus.Read => ReaderExitCode.Read,
                DocumentStatus.NoText => ReaderExitCode.NoText,
                DocumentStatus.Protected => ReaderExitCode.Protected,
                _ => ReaderExitCode.Damaged,
            });
        }
#pragma warning disable CA1031 // The reader must always exit with a known code.
        catch (Exception)
#pragma warning restore CA1031
        {
            return (int)ReaderExitCode.Damaged;
        }
    }
}
