// The registration spike's Windows side (RESULTS.md).
//   dotnet run spikes/registration/Windows/Driver.cs -- build
//       publishes the probe with NativeAOT (with and without its toast code, for the size), makes a code-signing
//       certificate in memory (exported under artifacts/ only, never imported on the host), packs and signs the MSIX
//       and builds and signs the MSI.
//   dotnet run spikes/registration/Windows/Driver.cs -- <session> [<session> …]
//       each session in a fresh Windows Sandbox (wsb start, the payload read-only at C:\spar\in and the results at
//       C:\spar\out, wsb connect), its user first made a standard user (taken out of Administrators as SYSTEM, signed
//       out, connected again), then each step with wsb exec. Every registration, certificate and install is the guest's;
//       nothing is registered on the host. Sessions: standard (the demotion alone), bare, msix, msi.
#:property ManagePackageVersionsCentrally=false
#:property PublishAot=false
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;

var repo = FindRepo(Directory.GetCurrentDirectory());
var spike = Path.Combine(repo, "spikes", "registration");
var root = Path.Combine(repo, "artifacts", "registration");
var payload = Path.Combine(root, "payload");
var kits = @"C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64";
var wix = Path.Combine(repo, "artifacts", "distribution", "tools", "wix.exe");
const string Password = "spar-spike";
const string Aumid = "com.example.RegProbe";

if (args is ["build"])
{
    Build();
    return;
}

CopyFolder(Path.Combine(spike, "Windows", "guest"), Path.Combine(payload, "guest"));
foreach (var session in args)
{
    RunSession(session);
}

void Build()
{
    Directory.CreateDirectory(payload);
    var sizes = new List<string>();

    var probe = Path.Combine(root, "probe");
    var plain = Path.Combine(root, "probe-without-toast");
    Run("dotnet", ["publish", Path.Combine(spike, "Probe"), "-c", "Release", "-o", probe, "-nr:false", "-v", "q"], TimeSpan.FromMinutes(10));
    Run("dotnet", ["publish", Path.Combine(spike, "Probe"), "-c", "Release", "-o", plain, "-p:ProbeToast=false", "-p:IntermediateOutputPath=" + Path.Combine(root, "obj-plain") + "\\", "-nr:false", "-v", "q"], TimeSpan.FromMinutes(10));
    sizes.Add($"probe with toast and activator: {new FileInfo(Path.Combine(probe, "RegProbe.exe")).Length:N0} bytes");
    sizes.Add($"probe without them: {new FileInfo(Path.Combine(plain, "RegProbe.exe")).Length:N0} bytes");

    var app = Path.Combine(payload, "app");
    Directory.CreateDirectory(app);
    File.Copy(Path.Combine(probe, "RegProbe.exe"), Path.Combine(app, "RegProbe.exe"), overwrite: true);
    File.WriteAllBytes(Path.Combine(app, "RegProbe.png"), Png.Square(64, 0xd9, 0x48, 0x2b));

    // The signing certificate: RSA 3072, code signing, made and exported here, never imported on the host.
    using var key = RSA.Create(3072);
    var request = new CertificateRequest("CN=Spar Spike", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
    request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
    request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.3")], false));
    using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    var pfx = Path.Combine(root, "spike.pfx");
    File.WriteAllBytes(pfx, certificate.Export(X509ContentType.Pfx, Password));
    File.WriteAllBytes(Path.Combine(payload, "spike.cer"), certificate.Export(X509ContentType.Cert));

    // MSIX: the probe, its logos and the manifest.
    var staging = Path.Combine(root, "msix-staging");
    if (Directory.Exists(staging))
    {
        Directory.Delete(staging, recursive: true);
    }

    Directory.CreateDirectory(Path.Combine(staging, "Assets"));
    File.Copy(Path.Combine(app, "RegProbe.exe"), Path.Combine(staging, "RegProbe.exe"));
    File.Copy(Path.Combine(spike, "Windows", "msix", "AppxManifest.xml"), Path.Combine(staging, "AppxManifest.xml"));
    foreach (var size in new[] { 44, 50, 150 })
    {
        File.WriteAllBytes(Path.Combine(staging, "Assets", $"Logo{size}.png"), Png.Square(size, 0xd9, 0x48, 0x2b));
    }

    var msix = Path.Combine(payload, "RegProbe.msix");
    Console.WriteLine(Run(Path.Combine(kits, "makeappx.exe"), ["pack", "/d", staging, "/p", msix, "/o"], TimeSpan.FromMinutes(5)));
    Console.WriteLine(Sign(msix));

    var msi = Path.Combine(payload, "RegProbe.msi");
    Console.WriteLine(Run(wix, ["build", Path.Combine(spike, "Windows", "msi", "Package.wxs"), "-arch", "x64", "-d", $"Payload={app}", "-o", msi], TimeSpan.FromMinutes(5)));
    File.Delete(Path.ChangeExtension(msi, ".wixpdb"));
    Console.WriteLine(Sign(msi));

    File.WriteAllLines(Path.Combine(root, "sizes.txt"), sizes);
    sizes.ForEach(Console.WriteLine);
}

string Sign(string file) =>
    Run(Path.Combine(kits, "signtool.exe"), ["sign", "/fd", "SHA256", "/f", Path.Combine(root, "spike.pfx"), "/p", Password, file], TimeSpan.FromMinutes(5));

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
    var connections = new List<Process>();
    try
    {
        Say(Run("wsb", ["start", "--id", id, "--config", configuration, "--raw"], TimeSpan.FromMinutes(5)));
        Wait("System");
        Connect();
        if (session != "diag-admin")
        {
            Demote();
        }

        switch (session)
        {
            case "standard":
                break;
            case "bare":
                Bare();
                break;
            case "msix":
                Msix();
                break;
            case "msi":
                Msi();
                break;
            case "diag" or "diag-admin":
                Diag();
                break;
            default:
                Say($"unknown session {session}");
                break;
        }
    }
    finally
    {
        Say(Run("wsb", ["stop", "--id", id, "--raw"], TimeSpan.FromMinutes(2)));
        foreach (var connection in connections)
        {
            connection.WaitForExit(10_000);
        }

        File.WriteAllLines(Path.Combine(output, "driver.log"), log);
        Console.WriteLine($"Results in {output}");
    }

    // The guest's user out of Administrators, signed out and connected again: a standard user, medium integrity.
    void Demote()
    {
        Captured("01-demote", "System", "net localgroup Administrators WDAGUtilityAccount /delete");
        Timed("sign out", "ExistingLogin", "shutdown /l");
        Thread.Sleep(10_000);
        Connect();
        Captured("02-user", "ExistingLogin", "whoami /groups | Select-String 'Administrators|Mandatory Label'");
        Say(Exec("System", @"cmd /c mkdir C:\spar\work & echo hello> C:\spar\work\a.sparreg & echo hello> C:\spar\work\b.sparregmsix & icacls C:\spar\work /grant *S-1-5-32-545:(OI)(CI)M"));
    }

    // The bare executable in the user's programs folder, registering itself part by part.
    void Bare()
    {
        const string Exe = @"%LOCALAPPDATA%\Programs\RegProbe\RegProbe.exe";
        Timed("copy", "ExistingLogin", @"cmd /c xcopy C:\spar\in\app %LOCALAPPDATA%\Programs\RegProbe\ /e /i /q /y");
        Step("snapshot", "10-clean");

        // Unregistered: a toast shows nothing (the distribution spike), so a click has nothing to reach.
        Probe(Exe, $"toast {Aumid} protocol t0");
        Step("click", "body", "11-toast-unregistered");

        // The protocol, the file type ("Open with" only) and the AppUserModelId key with its icon, no shortcut.
        Timed("register protocol,file,aumid", "ExistingLogin", $@"cmd /c ""{Exe}"" register {Aumid} protocol,file,aumid");
        Step("snapshot", "12-registered");
        Probe(Exe, $"toast {Aumid} protocol t1");
        Step("click", "body", "13-protocol-body-not-running");
        Probe(Exe, $"toast {Aumid} protocol t2");
        Step("click", "Open", "14-protocol-button-not-running");
        Step("open", "sparreg:hello?from=link", "15-link");
        Step("open", @"C:\spar\work\a.sparreg", "16-file-open-with-only");
        Say(Exec("ExistingLogin", "taskkill /f /im OpenWith.exe"));

        // The file type's default as well.
        Timed("register default", "ExistingLogin", $@"cmd /c ""{Exe}"" register {Aumid} default");
        Step("open", @"C:\spar\work\a.sparreg", "17-file-default");

        // The toast activator through the AppUserModelId key's CustomActivator, still no shortcut.
        Timed("register aumid,activator", "ExistingLogin", $@"cmd /c ""{Exe}"" register {Aumid} aumid,activator");
        Step("snapshot", "20-activator");
        Probe(Exe, $"toast {Aumid} com t3");
        Step("click", "body", "21-com-body-not-running");
        Thread.Sleep(20_000);
        Say(Exec("ExistingLogin", $@"cmd /c start """" ""{Exe}"" serve 40"));
        Thread.Sleep(2000);
        Probe(Exe, $"toast {Aumid} com t4");
        Step("click", "Open", "22-com-button-running");
        Thread.Sleep(2000);
        Probe(Exe, $"toast {Aumid} protocol t5");
        Step("click", "body", "23-protocol-body-running");
        Say(Exec("ExistingLogin", "taskkill /f /im RegProbe.exe"));

        // The shortcut with the AUMID and the activator, then the installed-apps entry.
        Timed("register shortcut,activator,entry", "ExistingLogin", $@"cmd /c ""{Exe}"" register {Aumid} aumid,activator,shortcut,entry");
        Step("snapshot", "30-shortcut-entry");
        Probe(Exe, $"toast {Aumid} com t6");
        Step("click", "body", "31-com-body-not-running-shortcut");
        Thread.Sleep(20_000);
        Step("settings", "32-installed-apps");

        // The installed-apps page hidden by policy; removal through the entry's own command still works.
        Captured("33-policy", "System", @"New-Item -Path HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer -Force | Out-Null; Set-ItemProperty HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer SettingsPageVisibility 'hide:appsfeatures'; Get-ItemProperty HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer");
        Step("settings", "34-installed-apps-hidden");
        Captured("35-uninstall-string", "ExistingLogin", $@"$u = (Get-ItemProperty HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{Aumid}).UninstallString; $u; cmd /c $u; 'exit ' + $LASTEXITCODE");
        Step("snapshot", "36-removed");
        Probe(Exe, $"toast {Aumid} com t7");
        Step("click", "body", "37-toast-after-removal");
    }

    // Why no toast appears: the notification state, a toast from PowerShell and one from the probe (guest\diag.ps1).
    void Diag()
    {
        const string Exe = @"%LOCALAPPDATA%\Programs\RegProbe\RegProbe.exe";
        Timed("copy", "ExistingLogin", @"cmd /c xcopy C:\spar\in\app %LOCALAPPDATA%\Programs\RegProbe\ /e /i /q /y");
        Timed("register protocol,aumid", "ExistingLogin", $@"cmd /c ""{Exe}"" register {Aumid} protocol,aumid");
        Timed("diag", "ExistingLogin", $@"powershell -NoProfile -ExecutionPolicy Bypass -File C:\spar\in\guest\diag.ps1 diag {Aumid}");
    }

    void Msix()
    {
        Timed("trust the certificate (guest)", "System", @"certutil -addstore TrustedPeople C:\spar\in\spike.cer");
        Captured("10-install", "ExistingLogin", @"Add-AppxPackage C:\spar\in\RegProbe.msix; (Get-AppxPackage com.example.RegProbe).PackageFamilyName | Out-File -Encoding ascii C:\spar\out\family.txt; Get-AppxPackage com.example.RegProbe");
        var family = File.Exists(Path.Combine(output, "family.txt")) ? File.ReadAllText(Path.Combine(output, "family.txt")).Trim() : "unknown";
        var aumid = family + "!App";
        const string Alias = @"%LOCALAPPDATA%\Microsoft\WindowsApps\regprobe-msix.exe";
        Step("snapshot", "11-installed");
        Probe(Alias, $"toast {aumid} protocol t1");
        Step("click", "body", "12-protocol-body-not-running");
        Probe(Alias, $"toast {aumid} com t2");
        Step("click", "body", "13-com-body-not-running");
        Thread.Sleep(20_000);
        Say(Exec("ExistingLogin", $@"cmd /c start """" ""{Alias}"" serve 40"));
        Thread.Sleep(2000);
        Probe(Alias, $"toast {aumid} com t3");
        Step("click", "Open", "14-com-button-running");
        Say(Exec("ExistingLogin", "taskkill /f /im RegProbe.exe"));
        Step("open", "sparreg-msix:hello?from=link", "15-link");
        Step("open", @"C:\spar\work\b.sparregmsix", "16-file");
        Say(Exec("ExistingLogin", "taskkill /f /im OpenWith.exe"));
        Captured("17-remove", "ExistingLogin", @"Get-AppxPackage com.example.RegProbe | Remove-AppxPackage; Get-AppxPackage com.example.RegProbe");
        Step("snapshot", "18-removed");
    }

    void Msi()
    {
        Timed("install per user", "ExistingLogin", @"msiexec /i C:\spar\in\RegProbe.msi /qn /l*v C:\spar\out\install.log");
        const string Exe = @"%LOCALAPPDATA%\Programs\RegProbe\RegProbe.exe";
        Step("snapshot", "10-installed");
        Probe(Exe, $"toast {Aumid} protocol t1");
        Step("click", "body", "11-protocol-body-not-running");
        Probe(Exe, $"toast {Aumid} com t2");
        Step("click", "body", "12-com-body-not-running");
        Thread.Sleep(20_000);
        Say(Exec("ExistingLogin", $@"cmd /c start """" ""{Exe}"" serve 40"));
        Thread.Sleep(2000);
        Probe(Exe, $"toast {Aumid} com t3");
        Step("click", "Open", "13-com-button-running");
        Say(Exec("ExistingLogin", "taskkill /f /im RegProbe.exe"));
        Step("open", "sparreg:hello?from=link", "14-link");
        Step("open", @"C:\spar\work\a.sparreg", "15-file-open-with-only");
        Say(Exec("ExistingLogin", "taskkill /f /im OpenWith.exe"));
        Timed("uninstall", "ExistingLogin", @"msiexec /x C:\spar\in\RegProbe.msi /qn /l*v C:\spar\out\uninstall.log");
        Step("snapshot", "16-removed");
    }

    void Probe(string exe, string arguments) => Timed($"probe {arguments}", "ExistingLogin", $@"cmd /c ""{exe}"" {arguments}");

    void Step(string step, string a, string? b = null)
    {
        var command = $@"powershell -NoProfile -ExecutionPolicy Bypass -File C:\spar\in\guest\step.ps1 {step} ""{a}""" + (b is null ? "" : $@" ""{b}""");
        Timed($"step {step} {b ?? a}", "ExistingLogin", command);
    }

    void Connect()
    {
        var connection = Process.Start(new ProcessStartInfo("wsb", ["connect", "--id", id, "--raw"]) { UseShellExecute = false, CreateNoWindow = true })!;
        connections.Add(connection);
        Wait("ExistingLogin");
        Thread.Sleep(5000);
    }

    // A PowerShell script whose output and errors go to C:\spar\out\<label>.txt (wsb exec returns the exit code only).
    void Captured(string label, string user, string script) =>
        Timed(label, user, PowerShell($@"& {{ {script} }} *>&1 | Out-File -Width 300 C:\spar\out\{label}.txt"));

    void Timed(string what, string user, string command)
    {
        var clock = Stopwatch.StartNew();
        var result = Exec(user, command);
        Say($"{what}: {clock.ElapsedMilliseconds} ms {result}");
    }

    string Exec(string user, string command) => Run("wsb", ["exec", "--id", id, "-r", user, "-c", command, "--raw"], TimeSpan.FromMinutes(6));

    void Wait(string user)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromMinutes(3))
        {
            var result = Run("wsb", ["exec", "--id", id, "-r", user, "-c", "cmd /c exit 0", "--raw"], TimeSpan.FromSeconds(60));
            if (result.Contains("\"ExitCode\":0", StringComparison.OrdinalIgnoreCase) || result.Contains("exitcode\": 0", StringComparison.OrdinalIgnoreCase))
            {
                Say($"ready as {user} after {clock.ElapsedMilliseconds} ms");
                return;
            }

            Thread.Sleep(2000);
        }

        Say($"not ready as {user} after {clock.ElapsedMilliseconds} ms");
    }

    void Say(string line)
    {
        log.Add($"{DateTime.Now:HH:mm:ss.fff} {line}");
        Console.WriteLine(line);
    }
}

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

/// <summary>A solid square PNG, for the icon and the package's logos.</summary>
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
