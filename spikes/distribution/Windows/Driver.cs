// The distribution spike's Windows side (RESULTS.md).
//   dotnet run spikes/distribution/Windows/Driver.cs -- build
//       publishes the probe (1.0.0 and 2.0.0) and the Notebook with NativeAOT, makes a code-signing certificate in memory
//       (never in a certificate store), packs MSIX with makeappx and MSI with WiX 6 (per user and per machine), signs
//       them with signtool, and writes sizes.json and signing.json.
//   dotnet run spikes/distribution/Windows/Driver.cs -- single msix msi-user msi-machine notebook
//       each named session in a fresh Windows Sandbox, as Spar's runner does (wsb start with the payload read-only at
//       C:\spar\in and the results at C:\spar\out, wsb connect, then each step with wsb exec). Every registration,
//       certificate and install is the guest's; nothing is registered on the host.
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
var spike = Path.Combine(repo, "spikes", "distribution");
var root = Path.Combine(repo, "artifacts", "distribution");
var payload = Path.Combine(root, "payload");
var kits = @"C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64";
var wix = Path.Combine(root, "tools", "wix.exe");
const string Password = "spar-spike";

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
    Directory.CreateDirectory(payload);
    var sizes = new Dictionary<string, long>();
    var signing = new List<string>();

    foreach (var version in new[] { "1.0.0", "2.0.0" })
    {
        var folder = Path.Combine(root, $"probe-{version}");
        Run("dotnet", ["publish", Path.Combine(spike, "Probe"), "-c", "Release", "-o", folder, $"-p:ProbeVersion={version}", "-nr:false", "-v", "q"], TimeSpan.FromMinutes(10));
        File.Delete(Path.Combine(folder, "DistProbe.pdb"));
    }

    var notebook = Path.Combine(root, "notebook");
    Run("dotnet", ["publish", Path.Combine(repo, "samples", "Notebook"), "-c", "Release", "-r", "win-x64", "-o", notebook, "-nr:false", "-v", "q"], TimeSpan.FromMinutes(20));
    foreach (var pdb in Directory.GetFiles(notebook, "*.pdb"))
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
    var pfx = Path.Combine(root, "spike.pfx");
    File.WriteAllBytes(pfx, certificate.Export(X509ContentType.Pfx, Password));
    File.WriteAllBytes(Path.Combine(payload, "spike.cer"), certificate.Export(X509ContentType.Cert));

    // The unsigned executable, then a signed copy: what signing adds and costs.
    var signedExe = Path.Combine(root, "signed", "DistProbe.exe");
    Directory.CreateDirectory(Path.GetDirectoryName(signedExe)!);
    File.Copy(Path.Combine(root, "probe-1.0.0", "DistProbe.exe"), signedExe, overwrite: true);
    signing.Add("exe " + Sign(signedExe));
    sizes["probe exe"] = new FileInfo(Path.Combine(root, "probe-1.0.0", "DistProbe.exe")).Length;
    sizes["probe exe signed"] = new FileInfo(signedExe).Length;

    // The probe's folders as the guest takes them, for the single-executable session.
    foreach (var version in new[] { "1.0.0", "2.0.0" })
    {
        CopyFolder(Path.Combine(root, $"probe-{version}"), Path.Combine(payload, $"probe-{version}"));
    }

    // MSIX: the probe in two versions, and the Notebook for its size and a run.
    var msix = Path.Combine(payload, "msix");
    Directory.CreateDirectory(msix);
    foreach (var version in new[] { "1.0.0", "2.0.0" })
    {
        var file = Path.Combine(msix, $"DistProbe-{version}.msix");
        Pack(Path.Combine(root, $"probe-{version}"), "DistProbe.exe", version + ".0", file);
        signing.Add($"msix {version} " + Sign(file));
    }

    var notebookMsix = Path.Combine(msix, "Notebook.msix");
    Pack(notebook, "Notebook.exe", "1.0.0.0", notebookMsix, name: "com.example.Notebook", display: "Notebook");
    signing.Add("notebook msix " + Sign(notebookMsix));
    sizes["probe msix"] = new FileInfo(Path.Combine(msix, "DistProbe-1.0.0.msix")).Length;
    sizes["notebook msix"] = new FileInfo(notebookMsix).Length;

    // MSI: per user and per machine, two versions each.
    var msi = Path.Combine(payload, "msi");
    Directory.CreateDirectory(msi);
    foreach (var scope in new[] { "perUser", "perMachine" })
    {
        foreach (var version in new[] { "1.0.0", "2.0.0" })
        {
            var file = Path.Combine(msi, $"DistProbe-{scope}-{version}.msi");
            var clock = Stopwatch.StartNew();
            Note(Run(wix, ["build", Path.Combine(spike, "Windows", "msi", "Package.wxs"), "-arch", "x64", "-d", $"Scope={scope}", "-d", $"Version={version}",
                "-d", $"Payload={Path.Combine(root, $"probe-{version}")}", "-o", file], TimeSpan.FromMinutes(5)));
            Note($"wix {scope} {version}: {clock.ElapsedMilliseconds} ms");
            signing.Add($"msi {scope} {version} " + Sign(file));
            File.Delete(Path.ChangeExtension(file, ".wixpdb"));
        }
    }

    sizes["probe msi"] = new FileInfo(Path.Combine(msi, "DistProbe-perUser-1.0.0.msi")).Length;

    // The Notebook's own files, and as a zip, for comparison.
    sizes["notebook folder"] = Directory.GetFiles(notebook, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length);
    sizes["notebook exe"] = new FileInfo(Path.Combine(notebook, "Notebook.exe")).Length;
    var zip = Path.Combine(root, "Notebook.zip");
    File.Delete(zip);
    ZipFile.CreateFromDirectory(notebook, zip, CompressionLevel.Optimal, includeBaseDirectory: false);
    sizes["notebook zip"] = new FileInfo(zip).Length;
    CopyFolder(notebook, Path.Combine(payload, "notebook"));

    CopyFolder(Path.Combine(spike, "Windows", "guest"), Path.Combine(payload, "guest"));
    File.WriteAllText(Path.Combine(root, "sizes.json"), JsonSerializer.Serialize(sizes, new JsonSerializerOptions { WriteIndented = true }));
    File.WriteAllLines(Path.Combine(root, "signing.txt"), signing);
    foreach (var (name, size) in sizes)
    {
        Console.WriteLine($"{name}: {size:N0}");
    }

    signing.ForEach(Console.WriteLine);
}

void Pack(string source, string exe, string version, string file, string name = "com.example.DistProbe", string display = "DistProbe")
{
    var staging = Path.Combine(root, "msix-staging", Path.GetFileNameWithoutExtension(file));
    if (Directory.Exists(staging))
    {
        Directory.Delete(staging, recursive: true);
    }

    CopyFolder(source, staging);
    var manifest = File.ReadAllText(Path.Combine(spike, "Windows", "msix", "AppxManifest.xml"))
        .Replace("VERSION", version).Replace("\"APP\"", $"\"{exe}\"")
        .Replace("com.example.DistProbe", name).Replace(">DistProbe<", $">{display}<").Replace("DisplayName=\"DistProbe\"", $"DisplayName=\"{display}\"");
    File.WriteAllText(Path.Combine(staging, "AppxManifest.xml"), manifest);
    Directory.CreateDirectory(Path.Combine(staging, "Assets"));
    foreach (var size in new[] { 44, 50, 150 })
    {
        File.WriteAllBytes(Path.Combine(staging, "Assets", $"Logo{size}.png"), Png.Square(size, 0x2f, 0x6f, 0xeb));
    }

    var clock = Stopwatch.StartNew();
    Note(Run(Path.Combine(kits, "makeappx.exe"), ["pack", "/d", staging, "/p", file, "/o"], TimeSpan.FromMinutes(5)));
    Note($"makeappx {Path.GetFileName(file)}: {clock.ElapsedMilliseconds} ms");
}

string Sign(string file)
{
    var before = new FileInfo(file).Length;
    var clock = Stopwatch.StartNew();
    var result = Run(Path.Combine(kits, "signtool.exe"), ["sign", "/fd", "SHA256", "/f", Path.Combine(root, "spike.pfx"), "/p", Password, file], TimeSpan.FromMinutes(5));
    var line = $"{Path.GetFileName(file)}: {clock.ElapsedMilliseconds} ms, {before:N0} -> {new FileInfo(file).Length:N0} bytes, {(result.StartsWith("exit 0", StringComparison.Ordinal) ? "signed" : result)}";
    Note("sign " + line);
    return line;
}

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
        Say(Exec("System", """cmd /c for /d %d in ("C:\Program Files (x86)\Microsoft\EdgeWebView\Application\1*") do if exist "%d\msedgewebview2.exe" (reg add "HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" /v pv /t REG_SZ /d "%~nxd" /f & reg add "HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\ClientState\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" /v EBWebView /t REG_SZ /d "%d" /f)"""));
        connect = Process.Start(new ProcessStartInfo("wsb", ["connect", "--id", id, "--raw"]) { UseShellExecute = false, CreateNoWindow = true });
        Wait("ExistingLogin");
        Thread.Sleep(5000);
        Say(Exec("System", @"cmd /c mkdir C:\spar\work & ver > C:\spar\out\ver.txt & echo note> C:\spar\work\a.sparnote"));
        Step("snapshot", "00-clean");
        Step("toast", "com.example.DistProbe", "01-toast-unregistered");

        switch (session)
        {
            case "single":
                Single();
                break;
            case "msix":
                Msix();
                break;
            case "msix-update":
                MsixUpdate();
                break;
            case "msi-user":
                Msi("perUser");
                break;
            case "msi-machine":
                Msi("perMachine");
                break;
            case "notebook":
                Notebook();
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

    // The single executable copied into the user's programs folder, then its own per-user registration.
    void Single()
    {
        const string Exe = @"%LOCALAPPDATA%\Programs\DistProbe\DistProbe.exe";
        Timed("copy", "ExistingLogin", @"cmd /c xcopy C:\spar\in\probe-1.0.0 %LOCALAPPDATA%\Programs\DistProbe\ /e /i /q /y");
        Timed("register", "ExistingLogin", $@"cmd /c ""{Exe}"" register com.example.DistProbe");
        Step("snapshot", "10-registered");
        Step("toast", "com.example.DistProbe", "11-toast-registered");
        Step("open", "sparprobe:hello?from=link", "12-protocol");
        Step("open", @"C:\spar\work\a.sparnote", "13-file");

        // An update while the app runs: the running executable cannot be overwritten, but it can be renamed.
        Say(Exec("ExistingLogin", $@"cmd /c start """" ""{Exe}"" wait 40"));
        Thread.Sleep(3000);
        Timed("overwrite while running", "ExistingLogin", @"cmd /c copy /y C:\spar\in\probe-2.0.0\DistProbe.exe %LOCALAPPDATA%\Programs\DistProbe\DistProbe.exe");
        Timed("rename while running, then copy", "ExistingLogin",
            @"cmd /c move /y %LOCALAPPDATA%\Programs\DistProbe\DistProbe.exe %LOCALAPPDATA%\Programs\DistProbe\DistProbe.old.exe && copy /y C:\spar\in\probe-2.0.0\DistProbe.exe %LOCALAPPDATA%\Programs\DistProbe\DistProbe.exe");
        Step("open", "sparprobe:after-update", "14-protocol-after-update");
        Timed("unregister", "ExistingLogin", $@"cmd /c ""{Exe}"" unregister com.example.DistProbe");
        Step("snapshot", "15-unregistered");
    }

    void Msix()
    {
        Timed("trust the certificate (guest)", "System", @"certutil -addstore TrustedPeople C:\spar\in\spike.cer");
        Timed("install 1.0.0", "ExistingLogin", PowerShell(@"Add-AppxPackage C:\spar\in\msix\DistProbe-1.0.0.msix"));
        Step("snapshot", "10-installed");
        var family = Exec("ExistingLogin", PowerShell(@"(Get-AppxPackage com.example.DistProbe).PackageFamilyName | Out-File -Encoding ascii C:\spar\out\family.txt"));
        Say(family);
        var aumid = File.Exists(Path.Combine(output, "family.txt")) ? File.ReadAllText(Path.Combine(output, "family.txt")).Trim() + "!App" : "unknown";
        Step("toast", aumid, "11-toast-package");
        Step("open", "sparprobe-msix:hello?from=link", "12-protocol");
        Step("open", @"C:\spar\work\a.sparnote", "13-file");
        Step("open", $@"shell:AppsFolder\{aumid}", "14-start-menu");

        // An update while the app runs, without and with the option that closes it.
        Say(Exec("ExistingLogin", $@"cmd /c start """" explorer.exe shell:AppsFolder\{aumid}"));
        Say(Exec("ExistingLogin", PowerShell(@"Start-Process -FilePath ((Get-AppxPackage com.example.DistProbe).InstallLocation + '\DistProbe.exe') -ArgumentList 'wait','60'")));
        Thread.Sleep(3000);
        Captured("20-update-while-running", "ExistingLogin", @"Add-AppxPackage C:\spar\in\msix\DistProbe-2.0.0.msix; 'after:'; Get-AppxPackage com.example.DistProbe | Select-Object Version, PackageFullName; 'processes:'; Get-Process DistProbe | Select-Object Id, Path");
        Captured("21-update-closing-the-app", "ExistingLogin", @"Add-AppxPackage C:\spar\in\msix\DistProbe-2.0.0.msix -ForceApplicationShutdown; 'after:'; Get-AppxPackage com.example.DistProbe | Select-Object Version, PackageFullName; 'processes:'; Get-Process DistProbe -ErrorAction SilentlyContinue | Select-Object Id, Path");
        Step("open", "sparprobe-msix:after-update", "15-protocol-after-update");
        Captured("22-downgrade", "ExistingLogin", @"Add-AppxPackage C:\spar\in\msix\DistProbe-1.0.0.msix; Get-AppxPackage com.example.DistProbe | Select-Object Version");
        Captured("23-remove", "ExistingLogin", @"Get-AppxPackage com.example.DistProbe | Remove-AppxPackage; 'left:'; Get-AppxPackage com.example.DistProbe; Test-Path ""$env:LOCALAPPDATA\Packages\com.example.DistProbe_*""");
        Step("snapshot", "16-removed");

        // Per machine: provisioned for every user (as SYSTEM), then what the signed-in user has.
        Captured("24-provision", "System", @"Add-AppxProvisionedPackage -Online -PackagePath C:\spar\in\msix\DistProbe-1.0.0.msix -SkipLicense; Get-AppxProvisionedPackage -Online | Where-Object DisplayName -like '*DistProbe*'");
        Thread.Sleep(5000);
        Step("snapshot", "17-provisioned");
        Captured("25-app-installer", "ExistingLogin", @"Get-AppxPackage Microsoft.DesktopAppInstaller | Select-Object Name, Version; (Get-Command Add-AppxPackage).Parameters.Keys | Where-Object { $_ -like '*AppInstaller*' -or $_ -like '*Defer*' -or $_ -like '*Force*' }");
    }

    // An update staged while the app runs and registered once it closes; then updates through an .appinstaller file
    // whose version the host changes, checked when the app starts (the OS's own mechanism, without the App Installer app).
    void MsixUpdate()
    {
        Timed("trust the certificate (guest)", "System", @"certutil -addstore TrustedPeople C:\spar\in\spike.cer");
        Captured("30-install", "ExistingLogin", @"Add-AppxPackage C:\spar\in\msix\DistProbe-1.0.0.msix; Get-AppxPackage com.example.DistProbe | Select-Object Version");
        Say(Exec("ExistingLogin", PowerShell(@"Start-Process -FilePath ((Get-AppxPackage com.example.DistProbe).InstallLocation + '\DistProbe.exe') -ArgumentList 'wait','20'")));
        Thread.Sleep(3000);
        Captured("31-deferred", "ExistingLogin", @"Add-AppxPackage C:\spar\in\msix\DistProbe-2.0.0.msix -DeferRegistrationWhenPackagesAreInUse; 'registered:'; Get-AppxPackage com.example.DistProbe | Select-Object Version; 'processes:'; Get-Process DistProbe | Select-Object Id, Path");
        Thread.Sleep(25000);
        Captured("32-after-the-app-closed", "ExistingLogin", @"Get-AppxPackage com.example.DistProbe | Select-Object Version");
        Step("open", "sparprobe-msix:after-deferred", "33-protocol-after-deferred");
        Captured("34-remove", "ExistingLogin", @"Get-AppxPackage com.example.DistProbe | Remove-AppxPackage; Get-AppxPackage com.example.DistProbe");

        File.WriteAllText(Path.Combine(output, "DistProbe.appinstaller"), AppInstaller("1.0.0.0"));
        Captured("35-appinstaller-install", "ExistingLogin", @"Add-AppxPackage -AppInstallerFile C:\spar\out\DistProbe.appinstaller; Get-AppxPackage com.example.DistProbe | Select-Object Version");
        File.WriteAllText(Path.Combine(output, "DistProbe.appinstaller"), AppInstaller("2.0.0.0"));
        Step("open", @"shell:AppsFolder\com.example.DistProbe_vgm383gq5ayrp!App", "36-first-start-after-new-version");
        Thread.Sleep(20000);
        Captured("37-version-after-first-start", "ExistingLogin", @"Get-AppxPackage com.example.DistProbe | Select-Object Version");
        Step("open", @"shell:AppsFolder\com.example.DistProbe_vgm383gq5ayrp!App", "38-second-start");
        Thread.Sleep(10000);
        Captured("39-version-after-second-start", "ExistingLogin", @"Get-AppxPackage com.example.DistProbe | Select-Object Version; Get-AppPackageLog -ActivityId ([guid]::Empty) -ErrorAction SilentlyContinue | Select-Object -First 1");
    }

    static string AppInstaller(string version) => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <AppInstaller xmlns="http://schemas.microsoft.com/appx/appinstaller/2018" Version="{version}" Uri="file:///C:/spar/out/DistProbe.appinstaller">
          <MainPackage Name="com.example.DistProbe" Publisher="CN=Spar Spike" Version="{version}" ProcessorArchitecture="x64"
            Uri="file:///C:/spar/in/msix/DistProbe-{version[..5]}.msix" />
          <UpdateSettings>
            <OnLaunch HoursBetweenUpdateChecks="0" />
          </UpdateSettings>
        </AppInstaller>
        """;

    // A PowerShell script whose output and errors go to C:\spar\out\<label>.txt (wsb exec returns the exit code only).
    void Captured(string label, string user, string script) =>
        Timed(label, user, PowerShell($@"& {{ {script} }} *>&1 | Format-List | Out-File -Width 300 C:\spar\out\{label}.txt"));

    void Msi(string scope)
    {
        var user = scope == "perUser" ? "ExistingLogin" : "System";

        // The first runs, with the certificate untrusted and the guest offline, spent 120 s of each msiexec checking the
        // signature; trusted, the check is local. MSI_UNTRUSTED=1 keeps the first runs' setup.
        if (Environment.GetEnvironmentVariable("MSI_UNTRUSTED") != "1")
        {
            Timed("trust the certificate (guest root)", "System", @"certutil -addstore Root C:\spar\in\spike.cer");
        }

        Timed($"install {scope} 1.0.0", user, $@"msiexec /i C:\spar\in\msi\DistProbe-{scope}-1.0.0.msi /qn /l*v C:\spar\out\install-1.0.0.log");
        Step("snapshot", "10-installed");
        Step("toast", "com.example.DistProbe", "11-toast-installed");
        Step("open", "sparprobe:hello?from=link", "12-protocol");
        Step("open", @"C:\spar\work\a.sparnote", "13-file");
        var exe = scope == "perUser" ? @"%LOCALAPPDATA%\Programs\DistProbe\DistProbe.exe" : @"%ProgramFiles%\DistProbe\DistProbe.exe";
        Say(Exec("ExistingLogin", $@"cmd /c start """" ""{exe}"" wait 300"));
        Thread.Sleep(3000);
        Say(Exec("ExistingLogin", PowerShell(@"Get-Process DistProbe | Select-Object Id, Path | Out-File C:\spar\out\running-before-upgrade.txt")));
        Timed($"upgrade {scope} to 2.0.0 while running", user, $@"msiexec /i C:\spar\in\msi\DistProbe-{scope}-2.0.0.msi /qn /l*v C:\spar\out\install-2.0.0.log");
        Step("snapshot", "14-upgraded");
        Step("open", "sparprobe:after-upgrade", "15-protocol-after-upgrade");
        Timed($"downgrade {scope} to 1.0.0", user, $@"msiexec /i C:\spar\in\msi\DistProbe-{scope}-1.0.0.msi /qn /l*v C:\spar\out\downgrade.log");
        Timed($"uninstall {scope}", user, $@"msiexec /x C:\spar\in\msi\DistProbe-{scope}-2.0.0.msi /qn /l*v C:\spar\out\uninstall.log");
        Step("snapshot", "16-uninstalled");
    }

    // The Notebook from its MSIX: does a Spar app start under package identity, and where do its data go?
    void Notebook()
    {
        Timed("trust the certificate (guest)", "System", @"certutil -addstore TrustedPeople C:\spar\in\spike.cer");
        Timed("install Notebook.msix", "ExistingLogin", PowerShell(@"Add-AppxPackage C:\spar\in\msix\Notebook.msix; (Get-AppxPackage com.example.Notebook).PackageFamilyName | Out-File -Encoding ascii C:\spar\out\family.txt"));
        var aumid = File.Exists(Path.Combine(output, "family.txt")) ? File.ReadAllText(Path.Combine(output, "family.txt")).Trim() + "!App" : "unknown";
        Say(Exec("ExistingLogin", $@"cmd /c start """" explorer.exe shell:AppsFolder\{aumid}"));
        Thread.Sleep(15000);
        Step("screenshot", "10-notebook-packaged");
        Say(Exec("ExistingLogin", PowerShell(@"Get-Process Notebook, msedgewebview2 -ErrorAction SilentlyContinue | Select-Object ProcessName, Id, Path | Out-File -Width 300 C:\spar\out\processes-packaged.txt")));
        Say(Exec("ExistingLogin", PowerShell(@"Get-ChildItem -Recurse -Directory -Depth 4 $env:LOCALAPPDATA, $env:APPDATA -ErrorAction SilentlyContinue | Where-Object { $_.FullName -match 'Notebook|example' } | Select-Object -ExpandProperty FullName | Out-File -Width 400 C:\spar\out\data-folders-packaged.txt")));
        Say(Exec("ExistingLogin", "taskkill /im Notebook.exe"));
        Thread.Sleep(3000);

        // The same Notebook unpackaged, from a copied folder, for comparison.
        Say(Exec("ExistingLogin", @"cmd /c xcopy C:\spar\in\notebook %LOCALAPPDATA%\Programs\Notebook\ /e /i /q /y"));
        Say(Exec("ExistingLogin", @"cmd /c start """" %LOCALAPPDATA%\Programs\Notebook\Notebook.exe"));
        Thread.Sleep(15000);
        Step("screenshot", "11-notebook-unpackaged");
        Say(Exec("ExistingLogin", PowerShell(@"Get-ChildItem -Recurse -Directory -Depth 4 $env:LOCALAPPDATA, $env:APPDATA -ErrorAction SilentlyContinue | Where-Object { $_.FullName -match 'Notebook|example' } | Select-Object -ExpandProperty FullName | Out-File -Width 400 C:\spar\out\data-folders-both.txt")));
        Say(Exec("ExistingLogin", "taskkill /im Notebook.exe"));
        Timed("remove Notebook.msix", "ExistingLogin", PowerShell(@"Get-AppxPackage com.example.Notebook | Remove-AppxPackage"));
        Say(Exec("ExistingLogin", PowerShell(@"Get-ChildItem -Recurse -Directory -Depth 4 $env:LOCALAPPDATA, $env:APPDATA -ErrorAction SilentlyContinue | Where-Object { $_.FullName -match 'Notebook|example' } | Select-Object -ExpandProperty FullName | Out-File -Width 400 C:\spar\out\data-folders-after-remove.txt")));
    }

    void Step(string step, string a, string? b = null)
    {
        var command = $@"powershell -NoProfile -ExecutionPolicy Bypass -File C:\spar\in\guest\step.ps1 {step} ""{a}""" + (b is null ? "" : $@" ""{b}""");
        Timed($"step {step} {b ?? a}", "ExistingLogin", command);
    }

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

static string PowerShell(string script) => $"powershell -NoProfile -ExecutionPolicy Bypass -Command \"{script.Replace("\"", "\\\"")}\"";

static void Note(string line) => Console.WriteLine(line);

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
