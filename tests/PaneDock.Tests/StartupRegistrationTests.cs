using Microsoft.VisualStudio.TestTools.UnitTesting;
using PaneDock.Core.Services;

namespace PaneDock.Tests;

[TestClass]
public sealed class StartupRegistrationTests
{
    [TestMethod]
    public void ResolveExecutablePath_HandlesAppExeAndDotnetHost()
    {
        var appExe = @"C:\Users\tester\AppData\Local\Programs\PaneDock\PaneDock.exe";
        Assert.AreEqual(
            appExe,
            StartupRegistrationService.ResolveExecutablePath(appExe, @"C:\Other", _ => false));

        var baseDir = @"D:\__work\PaneDock\build\Release";
        var baseExe = Path.Combine(baseDir, "PaneDock.exe");
        Assert.AreEqual(
            baseExe,
            StartupRegistrationService.ResolveExecutablePath(
                @"C:\Program Files\dotnet\dotnet.exe",
                baseDir,
                path => string.Equals(path, baseExe, StringComparison.OrdinalIgnoreCase)));

        Assert.IsNull(StartupRegistrationService.ResolveExecutablePath(
            @"C:\Program Files\dotnet\dotnet.exe",
            baseDir,
            _ => false));
    }

    [TestMethod]
    public void BuildAndExtractStartupCommand_HandlesSpacesAndQuotes()
    {
        var exe = @"C:\Program Files\PaneDock App\PaneDock.exe";
        var cmd = StartupRegistrationService.BuildStartupCommand(exe);
        Assert.AreEqual($"\"{exe}\"", cmd);
        Assert.AreEqual(exe, StartupRegistrationService.ExtractExecutablePath(cmd));
        Assert.AreEqual(exe, StartupRegistrationService.ExtractExecutablePath($"{exe} --minimized"));
        Assert.IsNull(StartupRegistrationService.ExtractExecutablePath("   "));
    }

    [TestMethod]
    public void IsRegistered_MatchesPaneDockExecutableOnly()
    {
        var exe = @"C:\Users\tester\AppData\Local\Programs\PaneDock\PaneDock.exe";
        Assert.IsTrue(StartupRegistrationService.IsRegistered($"\"{exe}\"", exe));
        Assert.IsTrue(StartupRegistrationService.IsRegistered(@"D:\OldLocation\PaneDock.exe", exe));
        Assert.IsFalse(StartupRegistrationService.IsRegistered(null, exe));
        Assert.IsFalse(StartupRegistrationService.IsRegistered(@"C:\Windows\System32\notepad.exe", exe));
    }
}
