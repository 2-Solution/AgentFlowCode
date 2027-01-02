namespace AgentFlowCode.UnitTests;

using AgentFlowCode.Api.Security;
using Shouldly;
using Xunit;

/// <summary>Numbers of an authenticator app and codes for an emergency (issue #111, ADR 0064).</summary>
public sealed class TwoFactorTests
{
    /// <summary>"12345678901234567890" of RFC 6238, in Base32.</summary>
    private const string Key = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";

    [Theory] // RFC 6238, appendix B, the last six digits.
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1111111111, "050471")]
    [InlineData(1234567890, "005924")]
    [InlineData(2000000000, "279037")]
    public void Number_IsTheOneOfTheStandard(long seconds, string number) =>
        TwoFactor.NumberAt(Key, TwoFactor.StepAt(DateTimeOffset.FromUnixTimeSeconds(seconds))).ShouldBe(number);

    [Fact]
    public void Number_WorksABitEarlyOrLate_ButOnlyOnce()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var step = TwoFactor.StepAt(now);

        foreach (var near in new[] { step - 1, step, step + 1 })
        {
            TwoFactor.StepOf(Key, TwoFactor.NumberAt(Key, near), now, 0).ShouldBe(near);
            TwoFactor.StepOf(Key, TwoFactor.NumberAt(Key, near), now, near).ShouldBeNull("used already");
        }

        TwoFactor.StepOf(Key, TwoFactor.NumberAt(Key, step - 2), now, 0).ShouldBeNull("too old");
    }

    [Fact]
    public void EmergencyCode_WorksOnce_HoweverItIsWritten()
    {
        var codes = TwoFactor.NewEmergencyCodes();
        codes.Count.ShouldBe(TwoFactor.EmergencyCodes);
        codes.ShouldBeUnique();
        var hashes = TwoFactor.HashesOf(codes);
        codes.ShouldAllBe(c => !hashes.Contains(c));

        var left = TwoFactor.Without(hashes, codes[3].ToLowerInvariant().Replace("-", "")).ShouldNotBeNull();

        TwoFactor.Without(left, codes[3]).ShouldBeNull();
        TwoFactor.Without(left, codes[4]).ShouldNotBeNull();
        TwoFactor.Without(null, codes[4]).ShouldBeNull();
    }

    [Fact]
    public void Address_IsReadByApps() =>
        TwoFactor.Address(Key, "mia m").ShouldBe($"otpauth://totp/AgentFlowCode:mia%20m?secret={Key}&issuer=AgentFlowCode");
}
