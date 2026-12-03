// Runs the Windows probes inside one fresh Windows Sandbox (M3f spike; see RESULTS.md), as Spar's runner does: wsb
// start with the payload read-only at C:\spar\in and the results at C:\spar\out, the guest's WebView2 registration
// pointed at the files it has, wsb connect, then each step with wsb exec. The guest has networking, so the network can
// be switched off inside it; nothing runs on the host's desktop, and every printer, crash report and Explorer restart
// is the guest's.
//   dotnet run spikes/system-services/Driver.cs [-- step ...]   steps: print taskbar awake network crash noprinter power
using System.Diagnostics;
using System.Xml.Linq;

var repo = FindRepo(Directory.GetCurrentDirectory());
var root = Path.Combine(repo, "artifacts", "system-services");
var payload = Path.Combine(root, "payload");
var output = Path.Combine(root, $"out-{DateTime.Now:yyyyMMdd-HHmmss}");
Directory.CreateDirectory(output);
string[] all = ["print", "taskbar", "awake", "network", "crash", "noprinter", "power"];
var steps = args.Length > 0 ? args : all;

Run("dotnet", ["publish", Path.Combine(repo, "spikes", "system-services", "Windows"), "-c", "Release", "-r", "win-x64", "--self-contained", "-o", payload, "-nologo", "-v", "q", "-nr:false"], TimeSpan.FromMinutes(10));
Run("dotnet", ["publish", Path.Combine(repo, "spikes", "system-services", "Crash"), "-c", "Release", "-r", "win-x64", "-o", Path.Combine(payload, "crash"), "-nologo", "-v", "q", "-nr:false"], TimeSpan.FromMinutes(10));

var id = Guid.NewGuid().ToString();
var configuration = new XElement(
    "Configuration",
    new XElement("Networking", "Default"),
    new XElement("ClipboardRedirection", "Disable"),
    new XElement("PrinterRedirection", "Disable"),
    new XElement("MappedFolders",
        new XElement("MappedFolder", new XElement("HostFolder", payload), new XElement("SandboxFolder", @"C:\spar\in"), new XElement("ReadOnly", "true")),
        new XElement("MappedFolder", new XElement("HostFolder", output), new XElement("SandboxFolder", @"C:\spar\out"), new XElement("ReadOnly", "false")))).ToString();

var log = new List<string>();
Process? connect = null;
const string Exe = @"C:\spar\in\SystemProbe.exe";
string Out(string name) => $@"C:\spar\out\{name}";
try
{
    Note(Run("wsb", ["start", "--id", id, "--config", configuration, "--raw"], TimeSpan.FromMinutes(5)));
    Wait("System");
    Note(Exec("System", """cmd /c for /d %d in ("C:\Program Files (x86)\Microsoft\EdgeWebView\Application\1*") do if exist "%d\msedgewebview2.exe" (reg add "HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" /v pv /t REG_SZ /d "%~nxd" /f & reg add "HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\ClientState\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" /v EBWebView /t REG_SZ /d "%d" /f)"""));
    connect = Connect();
    Wait("ExistingLogin");
    Thread.Sleep(5000);
    Note(Exec("System", $@"cmd /c mkdir C:\spar\work & powercfg /a > {Out("powercfg-a.txt")} 2>&1 & ver > {Out("ver.txt")}"));

    if (steps.Contains("print"))
    {
        // In the first two runs PowerShell's Get-Printer never returned, with the spooler running, so the printer is
        // added without the printer cmdlets, each call with a short limit.
        Note(Exec("System", $@"cmd /c sc query spooler > {Out("spooler-query.txt")} 2>&1"));
        Note("printers before: " + Short("System", $@"cmd /c reg query ""HKLM\SYSTEM\CurrentControlSet\Control\Print\Printers"" > {Out("printers-before.txt")} 2>&1"));

        // A printer that writes a PDF to a file with no dialog: the "Microsoft Print To PDF" driver on a file port (a
        // local port named by the file's path, added in the registry, then the spooler restarted).
        Note("port: " + Short("System", """cmd /c reg add "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Ports" /v "C:\spar\work\printed.pdf" /t REG_SZ /d "" /f & net stop spooler & net start spooler"""));
        Note("printer: " + Short("System", """cmd /c rundll32 printui.dll,PrintUIEntry /if /b "Spar PDF" /f "%windir%\inf\ntprint.inf" /r "C:\spar\work\printed.pdf" /m "Microsoft Print To PDF" /q"""));
        Note("printers after: " + Short("System", $@"cmd /c reg query ""HKLM\SYSTEM\CurrentControlSet\Control\Print\Printers"" > {Out("printers-after.txt")} 2>&1"));
        Note("default: " + Short("ExistingLogin", """cmd /c reg add "HKCU\Software\Microsoft\Windows NT\CurrentVersion\Windows" /v LegacyDefaultPrinterMode /t REG_DWORD /d 1 /f & rundll32 printui.dll,PrintUIEntry /y /n "Spar PDF" """));
        Probe("print", Out("print.json"), @"C:\spar\work\printed.pdf");
    }

    if (steps.Contains("taskbar"))
    {
        Probe("taskbar", Out("taskbar.json"), Out("taskbar"));
    }

    if (steps.Contains("awake"))
    {
        Background("awake", Out("awake.json"), "6");
        Thread.Sleep(2500);
        Note(Exec("System", $@"cmd /c powercfg /requests > {Out("powercfg-requests-set.txt")} 2>&1"));
        Thread.Sleep(6500);
        Note(Exec("System", $@"cmd /c powercfg /requests > {Out("powercfg-requests-cleared.txt")} 2>&1"));
        Thread.Sleep(5000);
    }

    if (steps.Contains("network"))
    {
        Background("network", Out("network.json"), "45");
        Thread.Sleep(12000);
        Note("network off: " + Exec("System", """powershell -NoProfile -Command "Get-NetAdapter | Disable-NetAdapter -Confirm:$false" """));
        Thread.Sleep(15000);
        Note("network on: " + Exec("System", """powershell -NoProfile -Command "Get-NetAdapter | Enable-NetAdapter -Confirm:$false" """));
        Thread.Sleep(22000);
    }

    if (steps.Contains("crash"))
    {
        foreach (var handler in new[] { "none", "handler-false", "handler-true" })
        {
            foreach (var mode in new[] { "clean", "main", "thread", "pool", "task", "callback", "stack", "failfast", "fault", "abort" })
            {
                var clock = Stopwatch.StartNew();
                var result = Run("wsb", ["exec", "--id", id, "-r", "ExistingLogin", "-c", $@"C:\spar\in\crash\Crash.exe {mode} C:\spar\out\crash\{handler} {handler}", "--raw"], TimeSpan.FromSeconds(90));
                Note($"crash {handler} {mode}: {clock.ElapsedMilliseconds} ms {result}");
            }
        }

        Note(Exec("System", $"""powershell -NoProfile -Command "Get-ChildItem -Recurse -ErrorAction SilentlyContinue C:\ProgramData\Microsoft\Windows\WER, C:\Users\WDAGUtilityAccount\AppData\Local\CrashDumps, C:\Users\WDAGUtilityAccount\AppData\Local\Microsoft\Windows\WER | Select-Object FullName, Length | Format-Table -AutoSize | Out-File -Width 300 {Out("wer-after-crashes.txt")}" """));
    }

    if (steps.Contains("noprinter"))
    {
        Note("remove printers: " + Short("System", """cmd /c for /f "tokens=*" %k in ('reg query "HKLM\SYSTEM\CurrentControlSet\Control\Print\Printers"') do rundll32 printui.dll,PrintUIEntry /dl /n "%~nxk" /q"""));
        Note("printers left: " + Short("System", $@"cmd /c reg query ""HKLM\SYSTEM\CurrentControlSet\Control\Print\Printers"" > {Out("printers-left.txt")} 2>&1"));
        Probe("noprinter", Out("noprinter.json"));
    }

    if (steps.Contains("power"))
    {
        // Lock the session, then reconnect the client, which signs the session in again.
        Background("power", Out("power.json"), "45");
        Thread.Sleep(6000);
        Note("lock: " + Exec("ExistingLogin", "rundll32 user32.dll,LockWorkStation"));
        Thread.Sleep(10000);
        Note("disconnect client");
        connect?.Kill(entireProcessTree: true);
        Thread.Sleep(3000);
        connect = Connect();
        Thread.Sleep(30000);
    }
}
finally
{
    Note(Run("wsb", ["stop", "--id", id, "--raw"], TimeSpan.FromMinutes(2)));
    connect?.WaitForExit(10_000);
    File.WriteAllLines(Path.Combine(output, "driver.log"), log);
    Console.WriteLine($"Results in {output}");
}

Process Connect() => Process.Start(new ProcessStartInfo("wsb", ["connect", "--id", id, "--raw"]) { UseShellExecute = false, CreateNoWindow = true })!;

string Exec(string user, string command) => Run("wsb", ["exec", "--id", id, "-r", user, "-c", command, "--raw"], TimeSpan.FromMinutes(6));

string Short(string user, string command) => Run("wsb", ["exec", "--id", id, "-r", user, "-c", command, "--raw"], TimeSpan.FromSeconds(90));

void Probe(params string[] probeArgs)
{
    var command = $"\"{Exe}\" " + string.Join(' ', probeArgs.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
    var clock = Stopwatch.StartNew();
    var result = Exec("ExistingLogin", command);
    Note($"{probeArgs[0]}: {clock.ElapsedMilliseconds} ms {result}");
}

void Background(params string[] probeArgs)
{
    var command = $"cmd /c start \"\" \"{Exe}\" " + string.Join(' ', probeArgs);
    Note($"{probeArgs[0]} started in the background: {Exec("ExistingLogin", command)}");
}

void Wait(string user)
{
    var clock = Stopwatch.StartNew();
    while (clock.Elapsed < TimeSpan.FromMinutes(4))
    {
        var result = Run("wsb", ["exec", "--id", id, "-r", user, "-c", "cmd /c exit 0", "--raw"], TimeSpan.FromSeconds(60));
        if (result.Contains("\"ExitCode\":0", StringComparison.OrdinalIgnoreCase) || result.Contains("exitcode\": 0", StringComparison.OrdinalIgnoreCase))
        {
            Note($"ready as {user} after {clock.ElapsedMilliseconds} ms");
            return;
        }

        Thread.Sleep(2000);
    }

    throw new TimeoutException($"The guest was not ready as {user}.");
}

void Note(string line)
{
    log.Add($"{DateTime.Now:HH:mm:ss.fff} {line}");
    Console.WriteLine(line);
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
