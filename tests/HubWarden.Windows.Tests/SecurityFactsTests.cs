using HubWarden.Core.Health;
using HubWarden.Platform;

namespace HubWarden.Windows.Tests;

/// <summary>Reads the values of the CI machine: its answers may change, but reading them must work.</summary>
public sealed class SecurityFactsTests(ITestOutputHelper output)
{
    [Fact]
    public void Windows_answers()
    {
        var facts = SecurityFactsReader.Read();
        output.WriteLine(facts.ToString());
        output.WriteLine(SecurityFactsReader.ReadSetup().ToString());

        Assert.NotEqual(FirmwareMode.Unknown, facts.Firmware);
        Assert.NotNull(facts.TpmVersion);
        Assert.NotNull(facts.MemoryIntegrity);
        Assert.NotNull(facts.RemoteDesktop);
        Assert.False(facts.Smb1);
        Assert.True(facts.AdminAccount);
    }

    [Fact]
    public void Every_point_of_the_tab_has_a_check() =>
        Assert.Equal(SecurityRules.Order, new SystemInfo().ReadSecurity().Select(c => c.Id));
}
