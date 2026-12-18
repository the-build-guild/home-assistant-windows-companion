using Companion.Core;
using Xunit;

namespace Companion.Tests;

public sealed class SetupTests
{
    private const string User = "S-1-5-21-100-200-300-1001";
    [Fact] public void SetupCapturesOwnerBeforeElevationAndForwardsSilentFlags()
    {
        var args = SetupOptions.InnerArguments(["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART"], User);
        Assert.Contains("/VERYSILENT", args); Assert.Equal("/OWNERSID=" + User, args.Last());
        Assert.True(SetupOptions.IsSilent(args));
    }
    [Theory] [InlineData("/OWNERSID=S-1-5-18")] [InlineData("/DIR=C:\\unexpected")] [InlineData("/RUN=other.exe")]
    public void SetupRejectsCallerIdentityOverrideOrArbitraryExecution(string argument) => Assert.Throws<ArgumentException>(() => SetupOptions.InnerArguments([argument], User));
    [Theory] [InlineData("S-1-5-18")] [InlineData("S-1-5-19")] [InlineData("S-1-5-20")] [InlineData("invalid")]
    public void SetupDoesNotAssignInteractiveOwnershipToServiceAccounts(string sid) => Assert.Throws<ArgumentException>(() => SetupOptions.InnerArguments([], sid));
    [Fact] public void SetupAllowsLocalLogsWithSpacesWithoutShellInterpolation()
    {
        const string log = "/LOG=C:\\local logs\\setup.log";
        Assert.Contains(log, SetupOptions.InnerArguments([log], User));
    }
    [Theory] [InlineData("/LOG=\\\\remote\\share\\log.txt")] [InlineData("/LOG=relative.log")]
    public void SetupLogPathMustBeLocalAndAbsolute(string log) => Assert.Throws<ArgumentException>(() => SetupOptions.InnerArguments([log], User));
}
