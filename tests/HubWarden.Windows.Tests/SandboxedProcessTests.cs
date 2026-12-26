using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HubWarden.Platform;

namespace HubWarden.Windows.Tests;

/// <summary>Checks the walls with Windows' own tools instead of our reader: whatever runs in there gets nothing.</summary>
public sealed class SandboxedProcessTests : IDisposable
{
    private static readonly string System32 = Environment.GetFolderPath(Environment.SpecialFolder.System);

    private readonly string _folder = Directory.CreateTempSubdirectory("hubwarden-sandbox").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(int? Code, string Output)> Cmd(string line, double seconds = 20)
    {
        var result = await SandboxedProcess.RunAsync(Path.Join(System32, "cmd.exe"), $"/d /c {line}", default, 10_000, TimeSpan.FromSeconds(seconds), Ct);
        return (result.ExitCode, Encoding.UTF8.GetString(result.Output));
    }

    [Fact]
    public async Task Runs_and_answers()
    {
        var (code, output) = await Cmd("echo hello");
        Assert.Equal((0, "hello"), (code, output.Trim()));
    }

    [Fact]
    public async Task Cannot_read_or_write_the_files_of_the_user()
    {
        var secret = Path.Join(_folder, "secret.txt");
        await File.WriteAllTextAsync(secret, "my secret", Ct);
        var (_, read) = await Cmd($"type \"{secret}\"");
        Assert.DoesNotContain("my secret", read, StringComparison.Ordinal);

        var target = Path.Join(_folder, "new.txt");
        await Cmd($"echo x > \"{target}\"");
        Assert.False(File.Exists(target));
        await Cmd($"del \"{secret}\"");
        Assert.True(File.Exists(secret));
    }

    [Fact]
    public async Task Cannot_start_a_program()
    {
        var (_, output) = await Cmd($"\"{Path.Join(System32, "cmd.exe")}\" /d /c echo started");
        Assert.DoesNotContain("started", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cannot_use_the_network()
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/";
        var curl = Path.Join(System32, "curl.exe");
        var local = await SandboxedProcess.RunAsync(curl, $"-s -m 3 {url}", default, 10_000, TimeSpan.FromSeconds(20), Ct);
        Assert.NotEqual(0, local.ExitCode);
        Assert.False(server.Pending());
    }

    [Fact]
    public async Task Stops_what_takes_too_long()
    {
        var clock = Stopwatch.StartNew();
        var (code, _) = await Cmd("for /l %i in (0,0,1) do @rem", 1);
        Assert.Null(code);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Stops_what_says_too_much()
    {
        var (code, output) = await Cmd("for /l %i in (0,0,1) do @echo too much");
        Assert.Null(code);
        Assert.Empty(output);
    }

    public void Dispose() => Directory.Delete(_folder, true);
}
