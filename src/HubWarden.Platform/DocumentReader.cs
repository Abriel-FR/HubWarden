using System.ComponentModel;
using System.Text;
using HubWarden.Core.Documents;
using HubWarden.Core.Logging;

namespace HubWarden.Platform;

/// <summary>
/// Reads documents through HubWarden.Reader.exe, one isolated process per document: a trapped file can harm neither the PC nor the next one.
/// The app opens the file and sends its bytes, so the reader needs no access to any file.
/// </summary>
public sealed class DocumentReader : IDocumentReader
{
    public const string ReaderFileName = "HubWarden.Reader.exe";

    private static readonly TimeSpan TextTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan OcrTimeout = TimeSpan.FromSeconds(60);

    private readonly string _readerPath;

    public DocumentReader()
        : this(Path.Join(AppContext.BaseDirectory, ReaderFileName))
    {
    }

    // Like the elevated helper: only ever looked up next to the app.
    internal DocumentReader(string readerPath) => _readerPath = readerPath;

    public Task<DocumentText> ReadAsync(string path, bool useOcr, CancellationToken cancellationToken) =>
        Task.Factory.StartNew(() => Read(path, useOcr, cancellationToken), cancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private DocumentText Read(string path, bool useOcr, CancellationToken cancellationToken)
    {
        if (DocumentFormats.Of(path) is not { } format || (format == DocumentFormat.Picture && !useOcr))
        {
            return DocumentText.Without(DocumentStatus.Unreadable);
        }

        byte[] content;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            if (file.Length > DocumentFormats.MaxFileSize)
            {
                return DocumentText.Without(DocumentStatus.TooLarge);
            }

            content = new byte[file.Length];
            file.ReadExactly(content);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return DocumentText.Without(DocumentStatus.Unreadable);
        }

        var result = Run(format, content, cancellationToken);
        return format == DocumentFormat.Pdf && result.Status == DocumentStatus.NoText && useOcr
            ? Run(DocumentFormat.ScannedPdf, content, cancellationToken)
            : result;
    }

    private DocumentText Run(DocumentFormat format, byte[] content, CancellationToken cancellationToken)
    {
        var isOcr = format is DocumentFormat.Picture or DocumentFormat.ScannedPdf;
        try
        {
            // UTF-8 takes at most three bytes per UTF-16 character.
            var answer = SandboxedProcess.Run(
                _readerPath, format.ToString(), content, DocumentFormats.MaxTextLength * 3, isOcr ? OcrTimeout : TextTimeout, cancellationToken);
            return (ReaderExitCode?)answer.ExitCode switch
            {
                ReaderExitCode.Read => new DocumentText(DocumentStatus.Read, Encoding.UTF8.GetString(answer.Output)) { IsOcr = isOcr },
                ReaderExitCode.NoText => DocumentText.Without(DocumentStatus.NoText) with { IsOcr = isOcr },
                ReaderExitCode.NoOcr => DocumentText.Without(DocumentStatus.NoOcr),
                ReaderExitCode.Protected => DocumentText.Without(DocumentStatus.Protected),
                _ => DocumentText.Without(File.Exists(_readerPath) ? DocumentStatus.Damaged : DocumentStatus.ReaderBlocked),
            };
        }
        catch (Win32Exception e)
        {
            // No name of file in the log.
            AppLog.Current.Error("reader", "the isolated reader did not start", e);
            return DocumentText.Without(DocumentStatus.ReaderBlocked);
        }
    }
}
