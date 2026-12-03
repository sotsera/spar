// The packaging spike (M4a step 1, RESULTS.md), in Windows Sandbox.
//   dotnet run spikes/packaging/Driver.cs -- build
//       publishes the Notebook and WindowHost (Production, NativeAOT), makes a code-signing certificate in memory (never
//       in a host certificate store), packs the Notebook's three MSIX variants with makeappx and signs them with signtool,
//       both taken from the Microsoft.Windows.SDK.BuildTools package, and stages the tools session's payload.
//   dotnet run spikes/packaging/Driver.cs -- data-redirected data-desktop6 data-excluded tools tray msi-sdk
//       each named session in a fresh Windows Sandbox (offline, the payload read-only at C:\spar\in, the results at
//       C:\spar\out). Every certificate, package, install and tray entry is the guest's; nothing is registered on the host.
#:property ManagePackageVersionsCentrally=false
#:property PublishAot=false
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

var repo = FindRepo(Directory.GetCurrentDirectory());
var spike = Path.Combine(repo, "spikes", "packaging");
var root = Path.Combine(repo, "artifacts", "packaging");
var payload = Path.Combine(root, "payload");
var nuget = Path.Combine(root, "nuget");
var sdkTools = Path.Combine(nuget, "bt", "bin", "10.0.28000.0", "x64");
var wixTools = Path.Combine(nuget, "wix", "tools", "net472", "x64");
const string Password = "spar-spike";

// The variants of the data-root question: what each adds to the manifest's properties and capabilities.
var variants = new Dictionary<string, (string Properties, string Capabilities, string MinVersion)>
{
    ["redirected"] = ("", "", "10.0.19045.0"),
    ["desktop6"] = ("<desktop6:FileSystemWriteVirtualization>disabled</desktop6:FileSystemWriteVirtualization>",
        "<rescap:Capability Name=\"unvirtualizedResources\" />", "10.0.19045.0"),
    ["excluded"] = ("<virtualization:FileSystemWriteVirtualization><virtualization:ExcludedDirectories>"
        + "<virtualization:ExcludedDirectory>$(KnownFolder:LocalAppData)\\com.example.Notebook</virtualization:ExcludedDirectory>"
        + "</virtualization:ExcludedDirectories></virtualization:FileSystemWriteVirtualization>",
        "<rescap:Capability Name=\"unvirtualizedResources\" />", "10.0.22000.0"),
};

if (args is ["build"])
{
    Build();
    return;
}

foreach (var session in args)
{
    RunSession(session);
}

void Build()
{
    if (Directory.Exists(payload))
    {
        Directory.Delete(payload, recursive: true);
    }

    Directory.CreateDirectory(payload);
    var notes = new List<string>();

    var notebook = Path.Combine(root, "notebook");
    var windowHost = Path.Combine(root, "windowhost");
    Timed(notes, "publish Notebook", () => Run("dotnet", ["publish", Path.Combine(repo, "samples", "Notebook"), "-c", "Release", "-r", "win-x64", "-o", notebook, "-nr:false", "-v", "q"], TimeSpan.FromMinutes(20)));
    Timed(notes, "publish WindowHost", () => Run("dotnet", ["publish", Path.Combine(repo, "tests", "apps", "WindowHost"), "-c", "Release", "-r", "win-x64", "-o", windowHost, "-nr:false", "-v", "q"], TimeSpan.FromMinutes(20)));
    foreach (var pdb in Directory.GetFiles(notebook, "*.pdb").Concat(Directory.GetFiles(windowHost, "*.pdb")))
    {
        File.Delete(pdb);
    }

    // The signing certificate: RSA 3072, code signing, made and exported here, never imported on the host.
    using var key = RSA.Create(3072);
    var request = new CertificateRequest("CN=Spar Spike", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
    request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
    request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.3")], false));
    using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    File.WriteAllBytes(Path.Combine(payload, "spike.pfx"), certificate.Export(X509ContentType.Pfx, Password));
    File.WriteAllBytes(Path.Combine(payload, "spike.cer"), certificate.Export(X509ContentType.Cert));

    // The three MSIX variants, packed and signed on the host with the NuGet package's tools.
    Directory.CreateDirectory(Path.Combine(payload, "msix"));
    foreach (var (name, variant) in variants)
    {
        var staging = Stage(notebook, name, variant);
        var file = Path.Combine(payload, "msix", $"Notebook-{name}.msix");
        Timed(notes, $"makeappx {name}", () => Run(Path.Combine(sdkTools, "makeappx.exe"), ["pack", "/d", staging, "/p", file, "/o"], TimeSpan.FromMinutes(5)));
        Timed(notes, $"signtool {name}", () => Sign(file));
    }

    // The tools session: the two packages' tool folders, an unsigned staging folder, the MSI's source and its probe.
    CopyFolder(sdkTools, Path.Combine(payload, "tools", "sdk"));
    CopyFolder(wixTools, Path.Combine(payload, "tools", "wix"));
    CopyFolder(Stage(notebook, "redirected", variants["redirected"]), Path.Combine(payload, "tools", "notebook-staging"));
    File.Copy(Path.Combine(spike, "msi", "Package.wxs"), Path.Combine(payload, "tools", "Package.wxs"));
    var probe = Path.Combine(repo, "artifacts", "distribution", "probe-1.0.0", "DistProbe.exe");
    Directory.CreateDirectory(Path.Combine(payload, "tools", "probe"));
    File.Copy(probe, Path.Combine(payload, "tools", "probe", "DistProbe.exe"));

    CopyFolder(notebook, Path.Combine(payload, "notebook"));
    CopyFolder(windowHost, Path.Combine(payload, "windowhost"));
    CopyFolder(Path.Combine(spike, "guest"), Path.Combine(payload, "guest"));
    File.WriteAllText(Path.Combine(payload, "tray-guid.txt"), TrayGuid("com.example.tests.WindowHost").ToString());

    var sizes = new Dictionary<string, long>
    {
        ["makeappx+signtool folder (x64)"] = FolderSize(sdkTools),
        ["wix net472 x64 folder"] = FolderSize(wixTools),
        ["Microsoft.Windows.SDK.BuildTools nupkg"] = new FileInfo(Path.Combine(nuget, "bt.nupkg")).Length,
        ["WixToolset.Sdk 6.0.2 nupkg"] = new FileInfo(Path.Combine(nuget, "wix.nupkg")).Length,
    };
    foreach (var file in Directory.GetFiles(Path.Combine(payload, "msix")))
    {
        sizes[Path.GetFileName(file)] = new FileInfo(file).Length;
    }

    Directory.CreateDirectory(Path.Combine(spike, "results"));
    File.WriteAllText(Path.Combine(spike, "results", "build.json"), JsonSerializer.Serialize(new { notes, sizes }, new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine(string.Join(Environment.NewLine, notes));
}

string Stage(string notebook, string name, (string Properties, string Capabilities, string MinVersion) variant)
{
    var staging = Path.Combine(root, "msix-staging", name);
    if (Directory.Exists(staging))
    {
        Directory.Delete(staging, recursive: true);
    }

    CopyFolder(notebook, staging);
    var manifest = File.ReadAllText(Path.Combine(spike, "msix", "AppxManifest.xml"))
        .Replace("{{VERSION}}", "1.0.0.0")
        .Replace("{{MINVERSION}}", variant.MinVersion)
        .Replace("{{PROPERTIES}}", variant.Properties)
        .Replace("{{CAPABILITIES}}", variant.Capabilities);
    File.WriteAllText(Path.Combine(staging, "AppxManifest.xml"), manifest);
    Directory.CreateDirectory(Path.Combine(staging, "Assets"));
    foreach (var size in new[] { 44, 50, 150 })
    {
        File.WriteAllBytes(Path.Combine(staging, "Assets", $"Logo{size}.png"), Png.Square(size, 0x2f, 0x6f, 0xeb));
    }

    return staging;
}

string Sign(string file) =>
    Run(Path.Combine(sdkTools, "signtool.exe"), ["sign", "/fd", "SHA256", "/f", Path.Combine(payload, "spike.pfx"), "/p", Password, file], TimeSpan.FromMinutes(5));

void RunSession(string session)
{
    var output = Path.Combine(root, $"out-{session}-{DateTime.Now:yyyyMMdd-HHmmss}");
    Directory.CreateDirectory(output);
    var id = Guid.NewGuid().ToString();
    var configuration = new XElement(
        "Configuration",
        new XElement("Networking", "Disable"),
        new XElement("ClipboardRedirection", "Disable"),
        new XElement("PrinterRedirection", "Disable"),
        new XElement("MappedFolders",
            new XElement("MappedFolder", new XElement("HostFolder", payload), new XElement("SandboxFolder", @"C:\spar\in"), new XElement("ReadOnly", "true")),
            new XElement("MappedFolder", new XElement("HostFolder", output), new XElement("SandboxFolder", @"C:\spar\out"), new XElement("ReadOnly", "false")))).ToString();

    var log = new List<string>();
    Process? connect = null;
    try
    {
        Say(Run("wsb", ["start", "--id", id, "--config", configuration, "--raw"], TimeSpan.FromMinutes(5)));
        Wait("System");
        // The guest's WebView2 Runtime, made findable as an installed one (as Spar's Sandbox runner does).
        Say(Exec("System", """cmd /c for /d %d in ("C:\Program Files (x86)\Microsoft\EdgeWebView\Application\1*") do if exist "%d\msedgewebview2.exe" (reg add "HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" /v pv /t REG_SZ /d "%~nxd" /f & reg add "HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\ClientState\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" /v EBWebView /t REG_SZ /d "%d" /f)"""));
        connect = Process.Start(new ProcessStartInfo("wsb", ["connect", "--id", id, "--raw"]) { UseShellExecute = false, CreateNoWindow = true });
        Wait("ExistingLogin");
        Thread.Sleep(5000);
        Say(Exec("System", @"cmd /c ver > C:\spar\out\ver.txt"));

        switch (session)
        {
            case "data-redirected":
            case "data-desktop6":
            case "data-excluded":
                Data(session["data-".Length..]);
                break;
            case "tools":
                Tools();
                break;
            case "tray":
                Tray();
                break;
            case "msi-sdk":
                MsiSdk();
                break;
            default:
                Say($"unknown session {session}");
                break;
        }
    }
    finally
    {
        Say(Run("wsb", ["stop", "--id", id, "--raw"], TimeSpan.FromMinutes(2)));
        connect?.WaitForExit(10_000);
        File.WriteAllLines(Path.Combine(output, "driver.log"), log);
        Console.WriteLine($"Results in {output}");
    }

    // The data root under each variant: packaged, then the same executable bare, then packaged again, then removed.
    void Data(string variant)
    {
        Timed2("trust the certificate (guest)", "System", @"certutil -addstore TrustedPeople C:\spar\in\spike.cer");
        Captured("00-install", "ExistingLogin", $@"Add-AppxPackage C:\spar\in\msix\Notebook-{variant}.msix; Get-AppxPackage com.example.Notebook | Select-Object Version, PackageFamilyName, InstallLocation; (Get-AppxPackage com.example.Notebook).PackageFamilyName | Out-File -Encoding ascii C:\spar\out\family.txt");
        var family = File.Exists(Path.Combine(output, "family.txt")) ? File.ReadAllText(Path.Combine(output, "family.txt")).Trim() : "";
        if (family.Length == 0)
        {
            Say("not installed; the variant stops here");
            return;
        }

        StartPackaged(family);
        Step("data", "10-packaged");
        Screenshot("10-packaged");
        Close();

        Say(Exec("ExistingLogin", @"cmd /c xcopy C:\spar\in\notebook %LOCALAPPDATA%\Programs\Notebook\ /e /i /q /y"));
        Say(Exec("ExistingLogin", @"cmd /c start """" %LOCALAPPDATA%\Programs\Notebook\Notebook.exe"));
        Thread.Sleep(20000);
        Step("data", "11-bare");
        Screenshot("11-bare");
        Close();

        StartPackaged(family);
        Step("data", "12-packaged-again");
        Close();

        Captured("13-remove", "ExistingLogin", "Get-AppxPackage com.example.Notebook | Remove-AppxPackage; Get-AppxPackage com.example.Notebook");
        Step("data", "14-removed");
    }

    void StartPackaged(string family)
    {
        Say(Exec("ExistingLogin", $@"cmd /c start """" explorer.exe shell:AppsFolder\{family}!App"));
        Thread.Sleep(20000);
        Say(Exec("ExistingLogin", PowerShell(@"Get-Process Notebook -ErrorAction SilentlyContinue | Select-Object Id, Path | Out-File -Append -Width 300 C:\spar\out\processes.txt")));
    }

    // A close as the user's would be (WM_CLOSE to the window), then a wait for the process to end.
    void Close()
    {
        Say(Exec("ExistingLogin", "taskkill /im Notebook.exe"));
        Thread.Sleep(6000);
        Say(Exec("ExistingLogin", PowerShell(@"if (Get-Process Notebook -ErrorAction SilentlyContinue) { 'still running' | Out-File -Append C:\spar\out\processes.txt; Stop-Process -Name Notebook -Force }")));
    }

    // makeappx, signtool and wix.exe straight from the NuGet packages' folders, in a guest with no Windows SDK or .NET SDK.
    void Tools()
    {
        Captured("00-guest-has", "ExistingLogin", @"'Windows Kits:'; Test-Path 'C:\Program Files (x86)\Windows Kits'; 'dotnet:'; Get-Command dotnet -ErrorAction SilentlyContinue; '.NET Framework release:'; (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full').Release; 'VC runtime:'; Test-Path C:\Windows\System32\vcruntime140.dll");
        Captured("10-makeappx", "ExistingLogin", @"$t = [Diagnostics.Stopwatch]::StartNew(); & C:\spar\in\tools\sdk\makeappx.exe pack /d C:\spar\in\tools\notebook-staging /p C:\spar\out\Notebook-guest.msix /o; 'exit ' + $LASTEXITCODE; 'ms ' + $t.ElapsedMilliseconds");
        Captured("11-sign-msix", "ExistingLogin", @"$t = [Diagnostics.Stopwatch]::StartNew(); & C:\spar\in\tools\sdk\signtool.exe sign /fd SHA256 /f C:\spar\in\spike.pfx /p " + Password + @" C:\spar\out\Notebook-guest.msix; 'exit ' + $LASTEXITCODE; 'ms ' + $t.ElapsedMilliseconds");
        Captured("12-sign-exe", "ExistingLogin", @"New-Item -ItemType Directory -Force C:\spar\out\exe | Out-Null; Copy-Item C:\spar\in\tools\probe\DistProbe.exe C:\spar\out\exe\; $t = [Diagnostics.Stopwatch]::StartNew(); & C:\spar\in\tools\sdk\signtool.exe sign /fd SHA256 /f C:\spar\in\spike.pfx /p " + Password + @" C:\spar\out\exe\DistProbe.exe; 'exit ' + $LASTEXITCODE; 'ms ' + $t.ElapsedMilliseconds");
        Captured("13-wix", "ExistingLogin", @"$t = [Diagnostics.Stopwatch]::StartNew(); & C:\spar\in\tools\wix\wix.exe build C:\spar\in\tools\Package.wxs -arch x64 -d Scope=perUser -d Version=1.0.0 -d Payload=C:\spar\out\exe -o C:\spar\out\DistProbe-guest.msi; 'exit ' + $LASTEXITCODE; 'ms ' + $t.ElapsedMilliseconds");
        Captured("14-sign-msi", "ExistingLogin", @"$t = [Diagnostics.Stopwatch]::StartNew(); & C:\spar\in\tools\sdk\signtool.exe sign /fd SHA256 /f C:\spar\in\spike.pfx /p " + Password + @" C:\spar\out\DistProbe-guest.msi; 'exit ' + $LASTEXITCODE; 'ms ' + $t.ElapsedMilliseconds");
        Timed2("trust the certificate (guest root and people)", "System", @"cmd /c certutil -addstore Root C:\spar\in\spike.cer & certutil -addstore TrustedPeople C:\spar\in\spike.cer");
        Captured("15-verify", "ExistingLogin", @"foreach ($f in 'C:\spar\out\Notebook-guest.msix', 'C:\spar\out\exe\DistProbe.exe', 'C:\spar\out\DistProbe-guest.msi') { & C:\spar\in\tools\sdk\signtool.exe verify /pa $f; 'exit ' + $LASTEXITCODE }");
        Captured("16-install-msix", "ExistingLogin", @"$t = [Diagnostics.Stopwatch]::StartNew(); Add-AppxPackage C:\spar\out\Notebook-guest.msix; 'ms ' + $t.ElapsedMilliseconds; Get-AppxPackage com.example.Notebook | Select-Object Version, PackageFullName");
        Timed2("install the guest-built MSI per user", "ExistingLogin", @"msiexec /i C:\spar\out\DistProbe-guest.msi /qn /l*v C:\spar\out\msi-install.log");
        Captured("17-msi-installed", "ExistingLogin", @"Test-Path $env:LOCALAPPDATA\Programs\DistProbe\DistProbe.exe; Get-ChildItem $env:LOCALAPPDATA\Programs\DistProbe");
        Say("sizes: " + string.Join(", ", Directory.GetFiles(output, "*.ms*").Select(f => $"{Path.GetFileName(f)} {new FileInfo(f).Length:N0}")));
    }

    // M4a step 5 (docs/evidence/m4a-msi.md): WindowHost's MSIs as Spar's SDK builds them (payload\msi-sdk\, unsigned,
    // versions 1.1.0, 1.2.0 and 1.3.0), per user by default, upgraded while running, refused a downgrade, removed; then
    // per machine with ALLUSERS=1, and removed.
    void MsiSdk()
    {
        const string Msi = @"C:\spar\in\msi-sdk\WindowHost-{0}-x64.msi";
        const string Link = @"%APPDATA%\Microsoft\Windows\Start Menu\Programs\Spar Window Host.lnk";
        string Install(string version, string extra = "") =>
            $@"msiexec /i {string.Format(Msi, version)} {extra} /qn /l*v C:\spar\out\install-{version}{extra.Replace(' ', '_').Replace('=', '-')}.log";

        Step("msi", "00-clean");
        Timed2("install 1.2.0 per user (default)", "ExistingLogin", Install("1.2.0"));
        Step("msi", "10-installed-1.2.0");

        Say(Exec("ExistingLogin", $@"cmd /c start """" ""{Link}"""));
        Thread.Sleep(20000);
        Step("msi", "11-started-1.2.0");
        Screenshot("11-started-1.2.0");

        Timed2("upgrade to 1.3.0 while 1.2.0 runs", "ExistingLogin", Install("1.3.0"));
        Step("msi", "12-upgraded-1.3.0");
        Say(Exec("ExistingLogin", "taskkill /f /im WindowHost.exe"));

        Say(Exec("ExistingLogin", $@"cmd /c start """" ""{Link}"""));
        Thread.Sleep(20000);
        Step("msi", "13-started-1.3.0");
        Say(Exec("ExistingLogin", "taskkill /im WindowHost.exe"));
        Thread.Sleep(6000);
        Say(Exec("ExistingLogin", "taskkill /f /im WindowHost.exe"));

        Timed2("downgrade to 1.1.0", "ExistingLogin", Install("1.1.0"));
        Step("msi", "14-downgrade-refused");

        Timed2("remove 1.3.0", "ExistingLogin", $@"msiexec /x {string.Format(Msi, "1.3.0")} /qn /l*v C:\spar\out\remove-1.3.0.log");
        Step("msi", "15-removed");

        Timed2("install 1.3.0 per machine (ALLUSERS=1)", "ExistingLogin", Install("1.3.0", "ALLUSERS=1"));
        Step("msi", "20-installed-machine");
        Timed2("remove the per-machine 1.3.0", "ExistingLogin", $@"msiexec /x {string.Format(Msi, "1.3.0")} ALLUSERS=1 /qn /l*v C:\spar\out\remove-machine.log");
        Step("msi", "21-removed-machine");
    }

    // WindowHost's Production tray icon from one folder, then from another, then with the first folder gone.
    void Tray()
    {
        var guid = File.ReadAllText(Path.Combine(payload, "tray-guid.txt")).Trim();
        Say(Exec("ExistingLogin", @"cmd /c xcopy C:\spar\in\windowhost %LOCALAPPDATA%\Programs\WindowHostA\ /e /i /q /y & xcopy C:\spar\in\windowhost %LOCALAPPDATA%\Programs\WindowHostB\ /e /i /q /y"));

        Say(Exec("ExistingLogin", @"cmd /c start """" %LOCALAPPDATA%\Programs\WindowHostA\WindowHost.exe --tray"));
        Thread.Sleep(20000);
        Step("tray", guid, "10-first-folder");
        EndAndRestartExplorer();

        Say(Exec("ExistingLogin", @"cmd /c start """" %LOCALAPPDATA%\Programs\WindowHostB\WindowHost.exe --tray"));
        Thread.Sleep(20000);
        Step("tray", guid, "11-second-folder");
        EndAndRestartExplorer();

        Say(Exec("ExistingLogin", @"cmd /c rmdir /s /q %LOCALAPPDATA%\Programs\WindowHostA"));
        Say(Exec("ExistingLogin", @"cmd /c start """" %LOCALAPPDATA%\Programs\WindowHostB\WindowHost.exe --tray"));
        Thread.Sleep(20000);
        Step("tray", guid, "12-first-folder-gone");
        EndAndRestartExplorer();

        Say(Exec("ExistingLogin", @"cmd /c start """" %LOCALAPPDATA%\Programs\WindowHostB\WindowHost.exe --tray"));
        Thread.Sleep(20000);
        Step("tray", guid, "13-second-folder-again");
    }

    // The app ended at once, and Explorer restarted so no icon of the ended process lingers on the taskbar.
    void EndAndRestartExplorer()
    {
        Say(Exec("ExistingLogin", "taskkill /f /im WindowHost.exe"));
        Say(Exec("ExistingLogin", "taskkill /f /im explorer.exe"));
        Thread.Sleep(10000);
        Say(Exec("ExistingLogin", PowerShell(@"if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer.exe }")));
        Thread.Sleep(8000);
        Say(Exec("ExistingLogin", PowerShell(@"(New-Object -ComObject Shell.Application).Windows() | ForEach-Object { $_.Quit() }")));
    }

    // A PowerShell script whose output and errors go to C:\spar\out\<label>.txt (wsb exec returns the exit code only).
    void Captured(string label, string user, string script) =>
        Timed2(label, user, PowerShell($@"& {{ {script} }} *>&1 | Format-List | Out-File -Width 300 C:\spar\out\{label}.txt"));

    void Step(string step, string a, string? b = null)
    {
        var command = $@"powershell -NoProfile -ExecutionPolicy Bypass -File C:\spar\in\guest\{step}.ps1 ""{a}""" + (b is null ? "" : $@" ""{b}""");
        Timed2($"{step} {b ?? a}", "ExistingLogin", command);
    }

    void Screenshot(string label) => Say(Exec("ExistingLogin", PowerShell(
        $@"Add-Type -AssemblyName System.Windows.Forms, System.Drawing; $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds; $m = New-Object System.Drawing.Bitmap $b.Width, $b.Height; $g = [System.Drawing.Graphics]::FromImage($m); $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size); $m.Save('C:\spar\out\{label}.png'); $g.Dispose(); $m.Dispose()")));

    void Timed2(string what, string user, string command)
    {
        var clock = Stopwatch.StartNew();
        var result = Exec(user, command);
        Say($"{what}: {clock.ElapsedMilliseconds} ms {result}");
    }

    string Exec(string user, string command) => Run("wsb", ["exec", "--id", id, "-r", user, "-c", command, "--raw"], TimeSpan.FromMinutes(6));

    void Wait(string user)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromMinutes(4))
        {
            var result = Run("wsb", ["exec", "--id", id, "-r", user, "-c", "cmd /c exit 0", "--raw"], TimeSpan.FromSeconds(60));
            if (result.Contains("\"ExitCode\":0", StringComparison.OrdinalIgnoreCase) || result.Contains("exitcode\": 0", StringComparison.OrdinalIgnoreCase))
            {
                Say($"ready as {user} after {clock.ElapsedMilliseconds} ms");
                return;
            }

            Thread.Sleep(2000);
        }

        throw new TimeoutException($"The guest was not ready as {user}.");
    }

    void Say(string line)
    {
        log.Add($"{DateTime.Now:HH:mm:ss.fff} {line}");
        Console.WriteLine(line);
    }
}

static void Timed(List<string> notes, string what, Func<string> action)
{
    var clock = Stopwatch.StartNew();
    var result = action();
    var line = $"{what}: {clock.ElapsedMilliseconds} ms, {result[..Math.Min(result.Length, 300)]}";
    notes.Add(line);
    Console.WriteLine(line);
}

// Spar's tray identity in Production (src/Spar.Windows/Menus/WindowsTray.cs, IdentityOf): a name-based GUID of the app id.
static Guid TrayGuid(string appId)
{
    var space = new Guid("5f1c3b0e-8a4d-4e7a-9c62-1d0b7a3e9f45");
    var bytes = new byte[16 + Encoding.UTF8.GetByteCount(appId)];
    _ = space.TryWriteBytes(bytes, bigEndian: true, out _);
    Encoding.UTF8.GetBytes(appId, bytes.AsSpan(16));
    var hash = SHA1.HashData(bytes);
    hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
    hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
    return new Guid(hash.AsSpan(0, 16), bigEndian: true);
}

static long FolderSize(string folder) => Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);

static string PowerShell(string script) => $"powershell -NoProfile -ExecutionPolicy Bypass -Command \"{script.Replace("\"", "\\\"")}\"";

static void CopyFolder(string from, string to)
{
    foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
    {
        var target = Path.Combine(to, Path.GetRelativePath(from, file));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target, overwrite: true);
    }
}

static string Run(string file, string[] args, TimeSpan limit)
{
    var start = new ProcessStartInfo(file, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
    using var process = Process.Start(start)!;
    var stdout = process.StandardOutput.ReadToEndAsync();
    var stderr = process.StandardError.ReadToEndAsync();
    if (!process.WaitForExit(limit))
    {
        process.Kill(entireProcessTree: true);
        return $"(timed out after {limit.TotalSeconds:0} s)";
    }

    return $"exit {process.ExitCode} {stdout.Result.Trim().Replace('\n', ' ')} {stderr.Result.Trim().Replace('\n', ' ')}";
}

static string FindRepo(string from)
{
    var directory = new DirectoryInfo(from);
    while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "global.json")))
    {
        directory = directory.Parent;
    }

    return directory?.FullName ?? throw new InvalidOperationException("Run it inside the repository.");
}

/// <summary>A solid square PNG, for the package's logos.</summary>
static class Png
{
    public static byte[] Square(int size, byte red, byte green, byte blue)
    {
        var raw = new byte[size * (1 + size * 3)];
        for (var y = 0; y < size; y++)
        {
            var row = y * (1 + size * 3);
            for (var x = 0; x < size; x++)
            {
                raw[row + 1 + x * 3] = red;
                raw[row + 2 + x * 3] = green;
                raw[row + 3 + x * 3] = blue;
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        WriteBig(header, 0, size);
        WriteBig(header, 4, size);
        header[8] = 8;
        header[9] = 2;
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        var length = new byte[4];
        WriteBig(length, 0, data.Length);
        png.Write(length);
        var body = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        png.Write(body);
        var crc = new byte[4];
        WriteBig(crc, 0, (int)Crc(body));
        png.Write(crc);
    }

    private static void WriteBig(byte[] target, int at, int value)
    {
        target[at] = (byte)(value >> 24);
        target[at + 1] = (byte)(value >> 16);
        target[at + 2] = (byte)(value >> 8);
        target[at + 3] = (byte)value;
    }

    private static uint Crc(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return crc ^ 0xFFFFFFFFu;
    }
}
