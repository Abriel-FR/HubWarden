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
        var text = await new DocumentReader(Reader).ReadAsync(Sample(name), Ct);
        Assert.Equal(DocumentStatus.Read, text.Status);
        Assert.Contains("Énergie Exemple SA", text.Text, StringComparison.Ordinal);
        Assert.Contains("12 août 2026", text.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("scan.pdf", DocumentStatus.NoText)]
    [InlineData("damaged.pdf", DocumentStatus.Damaged)]
    [InlineData("password.pdf", DocumentStatus.Protected)]
    [InlineData("missing.pdf", DocumentStatus.Unreadable)]
    public async Task Says_why_there_is_no_text(string name, DocumentStatus status) =>
        Assert.Equal(DocumentText.Without(status), await new DocumentReader(Reader).ReadAsync(Sample(name), Ct));

    [Fact]
    public async Task Says_when_the_reader_cannot_start() =>
        Assert.Equal(DocumentStatus.ReaderBlocked, (await new DocumentReader(Reader + ".missing").ReadAsync(Sample("invoice.pdf"), Ct)).Status);

    [Fact]
    public async Task Refuses_an_unknown_format() =>
        Assert.Equal((int)ReaderExitCode.InvalidArguments, (await SandboxedProcess.RunAsync(Reader, "Exe", default, 1000, TimeSpan.FromSeconds(20), Ct)).ExitCode);
}
