// Runs the Windows probe inside one fresh Windows Sandbox (M3e spike; see RESULTS.md), as Spar's runner does: wsb
// start with the payload read-only at C:\spar\in and the results at C:\spar\out, the guest's WebView2 registration
// pointed at the files it has, wsb connect, then each step with wsb exec as the signed-in user. Nothing runs on the
// host's desktop; every icon, registry entry and Explorer restart is the guest's.
//   dotnet run spikes/menus-tray/Driver.cs
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

var repo = FindRepo(Directory.GetCurrentDirectory());
var root = Path.Combine(repo, "artifacts", "menus-tray");
var payload = Path.Combine(root, "payload");
var output = Path.Combine(root, $"out-{DateTime.Now:yyyyMMdd-HHmmss}");
Directory.CreateDirectory(output);

Run("dotnet", ["publish", Path.Combine(repo, "spikes", "menus-tray", "Windows"), "-c", "Release", "-r", "win-x64", "--self-contained", "-o", payload, "-nologo", "-v", "q"], TimeSpan.FromMinutes(10));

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
    Note(Run("wsb", ["start", "--id", id, "--config", configuration, "--raw"], TimeSpan.FromMinutes(5)));
    Wait("System");
    Note(Exec("System", """cmd /c for /d %d in ("C:\Program Files (x86)\Microsoft\EdgeWebView\Application\1*") do if exist "%d\msedgewebview2.exe" (reg add "HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" /v pv /t REG_SZ /d "%~nxd" /f & reg add "HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\ClientState\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" /v EBWebView /t REG_SZ /d "%d" /f)"""));
    connect = Process.Start(new ProcessStartInfo("wsb", ["connect", "--id", id, "--raw"]) { UseShellExecute = false, CreateNoWindow = true });
    Wait("ExistingLogin");
    Thread.Sleep(5000);

    const string Exe = @"C:\spar\in\Menus.Windows.exe";
    const string Copy = @"C:\spar\work\copy\Menus.Windows.exe";
    string Out(string name) => $@"C:\spar\out\{name}.json";

    if (args is ["menus"])
    {
        Probe(Exe, "menus", Out("menus"));
        return;
    }

    Probe(Exe, "registry", Out("reg0"));

    // A numeric id: killed, then a clean run of the same executable.
    Probe(Exe, "tray", Out("t1-uid-kill"), "uid", "-", "kill", "Spike uid kill");
    var killed = Read("t1-uid-kill");
    Probe(Exe, "rect", Out("t1-rect"), (string)killed["window"]!.ToString(), "1");
    Probe(Exe, "tray", Out("t2-uid-clean"), "uid", "-", "clean", "Spike uid clean");
    Probe(Exe, "rect", Out("t2-old-rect"), killed["window"]!.ToString(), "1");
    Probe(Exe, "delete", Out("t2-old-delete"), killed["window"]!.ToString(), "1");
    Probe(Exe, "registry", Out("reg1"));

    // A GUID: killed, its icon looked for and removed by a later process, then added again.
    var guid = Guid.NewGuid().ToString();
    Probe(Exe, "tray", Out("t3-guid-kill"), "guid", guid, "kill", "Spike guid kill");
    Probe(Exe, "rect", Out("t3-rect"), "guid", guid);
    Probe(Exe, "delete", Out("t3-delete"), "guid", guid);
    Probe(Exe, "rect", Out("t3-rect-after"), "guid", guid);
    Probe(Exe, "tray", Out("t4-guid-again"), "guid", guid, "clean", "Spike guid again");

    // The same executable at another path: the same GUID, then a numeric id.
    Note(Exec("System", @"cmd /c xcopy C:\spar\in C:\spar\work\copy\ /e /i /q /y"));
    Probe(Copy, "tray", Out("t5-copy-same-guid"), "guid", guid, "clean", "Spike moved, same guid");
    Probe(Copy, "tray", Out("t6-copy-uid"), "uid", "-", "clean", "Spike moved, uid");
    Probe(Exe, "registry", Out("reg2"));

    // Removing the entries: do they come back after Explorer restarts, or when the icon shows again?
    Probe(Exe, "registry-delete", Out("reg-delete"), @"C:\spar\");
    Probe(Exe, "explorer", Out("explorer1"));
    Probe(Exe, "tray", Out("t7-after-delete"), "uid", "-", "clean", "Spike after delete");
    Probe(Exe, "registry", Out("reg3"));

    // A click, the menu and Explorer's restart, on the taskbar (promoted, as the user would in Settings).
    Probe(Exe, "promote", Out("promote"), @"C:\spar\in\");
    Probe(Exe, "explorer", Out("explorer2"));
    Probe(Exe, "tray", Out("t8-interact-hidden"), "uid", "-", "interact", "Spike interact", "hidden");
    Probe(Exe, "tray", Out("t9-interact-message"), "uid", "-", "interact", "Spike interact message", "message");
    Probe(Exe, "registry", Out("reg4"));

    // The popup menu and the browser's dialogs.
    Probe(Exe, "menus", Out("menus"));
}
finally
{
    Note(Run("wsb", ["stop", "--id", id, "--raw"], TimeSpan.FromMinutes(2)));
    connect?.WaitForExit(10_000);
    File.WriteAllLines(Path.Combine(output, "driver.log"), log);
    Console.WriteLine($"Results in {output}");
}

string Exec(string user, string command) => Run("wsb", ["exec", "--id", id, "-r", user, "-c", command, "--raw"], TimeSpan.FromMinutes(4));

void Probe(string exe, params string[] args)
{
    var command = $"\"{exe}\" " + string.Join(' ', args.Select(a => a.Contains(' ') || a.Length == 0 ? $"\"{a}\"" : a));
    var clock = Stopwatch.StartNew();
    var result = Exec("ExistingLogin", command);
    Note($"{args[0]} {string.Join(' ', args.Skip(1))}: {clock.ElapsedMilliseconds} ms {result}");
}

JsonObject Read(string name)
{
    var file = Path.Combine(output, name + ".json");
    for (var i = 0; i < 50 && !File.Exists(file); i++)
    {
        Thread.Sleep(100);
    }

    return JsonNode.Parse(File.ReadAllText(file))!.AsObject();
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
