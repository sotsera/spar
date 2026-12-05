using System.Buffers.Binary;
using Spar.Testing;

namespace Spar.WindowTests;

/// <summary>
/// The bare executable's own registration (<c>docs/app-model.md</c> 3.25) on WindowHost's Production executable, which
/// declares <c>OnFirstStart()</c>. On Linux, in the launch's own <c>XDG_DATA_HOME</c>: the first start writes the
/// desktop file, the MIME types and the app's icon, <c>--spar-unregister</c> removes them without a window and exits 0,
/// and a later start does not register again. On Windows the black box moves <c>LOCALAPPDATA</c>, which the registry cannot follow, so the
/// start registers nothing and <c>--spar-unregister</c> refuses: no test writes the developer's registry. The real
/// registry is checked in Windows Sandbox (M4b's exit).
/// </summary>
[Trait("Surface", "BlackBox")]
public sealed class RegistrationBlackBoxTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_first_start_registers_and_spar_unregister_removes_it_for_good()
    {
        WindowSupport.SkipUnlessBlackBox();
        await using var first = await SparBlackBox.LaunchAsync(Projects.WindowHost, o => { }, Token);
        if (OperatingSystem.IsWindows())
        {
            await BlackBoxLog.UntilLoggedAsync(first, "The app's own registration is skipped: LOCALAPPDATA is not the user's own folder", Token);
            Assert.Equal(0, await first.CloseAsync(Token));
            Assert.Equal(1, await UnregisterAsync(first));
            return;
        }

        var desktop = Path.Combine(first.LocalAppData, "applications", Projects.WindowHost.AppId + ".desktop");
        var mime = Path.Combine(first.LocalAppData, "mime", "packages", Projects.WindowHost.AppId + ".xml");
        await BlackBoxLog.UntilLoggedAsync(first, "The app registered itself for the current user (its first start)", Token);
        var entry = await File.ReadAllTextAsync(desktop, Token);
        Assert.Contains(" --spar-open %U\n", entry, StringComparison.Ordinal);
        Assert.Contains(Path.GetFileName(Projects.WindowHost.ExecutablePath), entry, StringComparison.Ordinal);
        Assert.Contains($"MimeType=x-scheme-handler/windowhost;application/x-{Projects.WindowHost.AppId.ToLowerInvariant()}-winhost;\n", entry, StringComparison.Ordinal);
        Assert.Contains("X-Spar-Registration=", entry, StringComparison.Ordinal);
        Assert.True(File.Exists(mime));

        // The icon the build made from SparAppIcon, in the user's hicolor theme under the name the desktop file gives.
        var icon = Path.Combine(first.LocalAppData, "icons", "hicolor", "256x256", "apps", Projects.WindowHost.AppId + ".png");
        Assert.Contains($"Icon={Projects.WindowHost.AppId}\n", entry, StringComparison.Ordinal);
        Assert.Equal((256, 256), PngSize(await File.ReadAllBytesAsync(icon, Token)));
        Assert.Equal(0, await first.CloseAsync(Token));

        Assert.Equal(0, await UnregisterAsync(first));
        Assert.False(File.Exists(desktop));
        Assert.False(File.Exists(mime));
        Assert.False(File.Exists(icon));

        await using var later = await SparBlackBox.LaunchAsync(Projects.WindowHost, o => o.DataRoot = first.DataRoot, Token);
        await BlackBoxLog.UntilLoggedAsync(later, "it was removed after an earlier start registered it", Token);
        Assert.False(File.Exists(desktop));
        Assert.Equal(0, await later.CloseAsync(Token));
    }

    /// <summary>A PNG's width and height, from its signature and IHDR chunk.</summary>
    private static (int Width, int Height) PngSize(byte[] png)
    {
        Assert.True(png.AsSpan().StartsWith((byte[])[0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]), "Not a PNG file.");
        return (BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
    }

    /// <summary>A launch with <c>--spar-unregister</c> alone on the first one's data root, which shows no window.</summary>
    private static async Task<int> UnregisterAsync(SparBlackBoxApp first)
    {
        await using var removal = await SparBlackBox.LaunchAsync(Projects.WindowHost, o =>
        {
            o.DataRoot = first.DataRoot;
            o.WaitForReady = false;
            o.Arguments.Add("--spar-unregister");
        }, Token);
        return await removal.WaitForExitAsync(Token);
    }
}
