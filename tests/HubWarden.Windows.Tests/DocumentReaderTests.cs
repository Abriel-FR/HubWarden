using System.ComponentModel;
using HubWarden.Core.Documents;
using HubWarden.Platform;

namespace HubWarden.Windows.Tests;

public sealed class DocumentReaderTests
{
    private static readonly string Reader = Environment.GetEnvironmentVariable("HUBWARDEN_READER") ?? throw new InvalidOperationException("HUBWARDEN_READER is not set.");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Sample(string name) => Path.Join(AppContext.BaseDirectory, "Samples", name);

    [Theory]
    [InlineData("invoice.pdf")]
    [InlineData("invoice.docx")]
    public async Task Reads_the_text(string name)
    {
        var text = await new DocumentReader(Reader).ReadAsync(Sample(name), false, Ct);
        Assert.Equal(DocumentStatus.Read, text.Status);
        Assert.Contains("Énergie Exemple SA", text.Text, StringComparison.Ordinal);
        Assert.Contains("12 août 2026", text.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("scan.pdf", DocumentStatus.NoText)]
    [InlineData("damaged.pdf", DocumentStatus.Damaged)]
    [InlineData("password.pdf", DocumentStatus.Protected)]
    [InlineData("missing.pdf", DocumentStatus.Unreadable)]
    [InlineData("scan.jpg", DocumentStatus.Unreadable)] // Pictures need the OCR option.
    public async Task Says_why_there_is_no_text(string name, DocumentStatus status) =>
        Assert.Equal(DocumentText.Without(status), await new DocumentReader(Reader).ReadAsync(Sample(name), false, Ct));

    [Theory]
    [InlineData("scan.pdf")]
    [InlineData("scan.jpg")]
    public async Task Reads_a_scan_with_the_recognition_of_Windows(string name)
    {
        var text = await new DocumentReader(Reader).ReadAsync(Sample(name), true, Ct);
        Assert.Equal((DocumentStatus.Read, true), (text.Status, text.IsOcr));
        Assert.Contains("Facture", text.Text, StringComparison.Ordinal);
        Assert.Contains("1234567", text.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Says_when_the_reader_cannot_start() =>
        Assert.Equal(DocumentStatus.ReaderBlocked, (await new DocumentReader(Reader + ".missing").ReadAsync(Sample("invoice.pdf"), false, Ct)).Status);

    [Fact]
    public void Refuses_an_unknown_format() =>
        Assert.Equal((int)ReaderExitCode.InvalidArguments, SandboxedProcess.Run(Reader, "Exe", default, 1000, TimeSpan.FromSeconds(20), Ct).ExitCode);
}
