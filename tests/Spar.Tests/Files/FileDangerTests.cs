using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Spar.Tests.Files;

/// <summary>
/// Each OS's own judgement of a file that can run code when opened (decision "M3e's decide-first questions", item 7),
/// on the machine itself: Windows' <c>AssocIsDangerous</c>; Linux's execute bit, <c>.desktop</c> files and
/// executables' content types (shared-mime-info counts shell scripts among them), with other text files (GIO counts
/// every one as a possible script) left openable.
/// </summary>
public sealed class FileDangerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("spar-danger-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("run.bat", true)]
    [InlineData("run.cmd", true)]
    [InlineData("setup.exe", true)]
    [InlineData("settings.reg", true)]
    [InlineData("script.ps1", true)]
    [InlineData("server.crt", true)]
    [InlineData("server.cer", true)]
    [InlineData("disk.iso", true)]
    [InlineData("disk.vhdx", true)]
    [InlineData("report.csv", false)]
    [InlineData("manual.pdf", false)]
    [InlineData("notes.txt", false)]
    [InlineData("README", false)]
    [SupportedOSPlatform("windows")]
    public void Windows_reports_its_own_dangerous_types(string name, bool dangerous)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows' own judgement.");

        Assert.Equal(dangerous, new Spar.Windows.WindowsShell().IsDangerous(Write(name)));
    }

    [Theory]
    [InlineData("launcher.desktop", false, true)]
    [InlineData("tool", true, true)]
    [InlineData("run.sh", true, true)]
    [InlineData("run.sh", false, true)]
    [InlineData("report.csv", false, false)]
    [InlineData("notes.txt", false, false)]
    [InlineData("library.so", false, true)]
    [SupportedOSPlatform("linux")]
    public void Linux_reports_executables_desktop_files_and_executable_types(string name, bool executeBit, bool dangerous)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux's own judgement.");
        var path = Write(name);
        if (executeBit)
        {
            File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute);
        }

        Assert.Equal(dangerous, new Spar.Linux.LinuxShell().IsDangerous(path));
    }

    private string Write(string name)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, "x");
        return path;
    }
}

/// <summary>Windows' lookup of a type's program before opening a file (reads the associations; opens nothing).</summary>
public sealed class ProgramLookupTests
{
    [Theory]
    [InlineData(".html", true)]
    [InlineData(".sparunknown", false)]
    [InlineData("", false)]
    [SupportedOSPlatform("windows")]
    public void A_type_has_a_program_only_when_one_is_registered_and_on_disk(string extension, bool expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows' associations.");

        Assert.Equal(expected, Spar.Windows.WindowsShell.HasProgram(extension));
    }
}

/// <summary>The hand-declared <c>SHELLEXECUTEINFOW</c> has the 64-bit layout of shellapi.h: 112 bytes.</summary>
[SupportedOSPlatform("windows10.0.17763")]
public sealed class ShellExecuteLayoutTests
{
    [Fact]
    public void The_structure_is_112_bytes_on_64_bit_windows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows' structure.");

        Assert.Equal(112, Marshal.SizeOf<Spar.Windows.Interop.ShellExecute.Info>());
    }
}
