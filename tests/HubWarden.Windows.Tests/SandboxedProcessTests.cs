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

    private static (int? Code, string Output) Cmd(string line, double seconds = 20)
    {
        var result = SandboxedProcess.Run(Path.Join(System32, "cmd.exe"), $"/d /c {line}", default, 10_000, TimeSpan.FromSeconds(seconds), Ct);
        return (result.ExitCode, Encoding.UTF8.GetString(result.Output));
    }

    [Fact]
    public void Runs_and_answers()
    {
        var (code, output) = Cmd("echo hello");
        Assert.Equal((0, "hello"), (code, output.Trim()));
    }

    [Fact]
    public async Task Cannot_read_or_write_the_files_of_the_user()
    {
        var secret = Path.Join(_folder, "secret.txt");
        await File.WriteAllTextAsync(secret, "my secret", Ct);
        var (_, read) = Cmd($"type \"{secret}\"");
        Assert.DoesNotContain("my secret", read, StringComparison.Ordinal);

        var target = Path.Join(_folder, "new.txt");
        Cmd($"echo x > \"{target}\"");
        Assert.False(File.Exists(target));
        Cmd($"del \"{secret}\"");
        Assert.True(File.Exists(secret));
    }

    [Fact]
    public void Cannot_start_a_program()
    {
        var (_, output) = Cmd($"\"{Path.Join(System32, "cmd.exe")}\" /d /c echo started");
        Assert.DoesNotContain("started", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Cannot_use_the_network()
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/";
        var curl = Path.Join(System32, "curl.exe");
        var local = SandboxedProcess.Run(curl, $"-s -m 3 {url}", default, 10_000, TimeSpan.FromSeconds(20), Ct);
        Assert.NotEqual(0, local.ExitCode);
        Assert.False(server.Pending());
    }

    [Fact]
    public void Stops_what_takes_too_long()
    {
        var clock = Stopwatch.StartNew();
        var (code, _) = Cmd("for /l %i in (0,0,1) do @rem", 1);
        Assert.Null(code);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Stops_at_once_when_cancelled()
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var clock = Stopwatch.StartNew();
        Assert.Throws<OperationCanceledException>(() => SandboxedProcess.Run(
            Path.Join(System32, "cmd.exe"), "/d /c for /l %i in (0,0,1) do @rem", default, 10_000, TimeSpan.FromSeconds(60), cancel.Token));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Does_not_wait_for_the_shared_threads_of_a_busy_app()
    {
        var ct = Ct;
        using var free = new ManualResetEventSlim();
        var busy = Enumerable.Range(0, 500).Select(_ => Task.Run(() => free.Wait(ct), ct)).ToArray();
        try
        {
            var clock = Stopwatch.StartNew();
            Assert.Equal(0, Cmd("echo hello").Code);
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5));
        }
        finally
        {
            free.Set();
            await Task.WhenAll(busy); // Many only start now, and still need the event.
        }
    }

    [Fact]
    public void Stops_what_says_too_much()
    {
        var (code, output) = Cmd("for /l %i in (0,0,1) do @echo too much");
        Assert.Null(code);
        Assert.Empty(output);
    }

    public void Dispose() => Directory.Delete(_folder, true);
}
