// RegProbe, the app the registration spike registers and notifies from (RESULTS.md). Each start appends one JSON line
// to launches.jsonl (C:\spar\out in the guest): its arguments, path, package identity and user, so a link, a file and a
// click on a notification show up as launches or activations.
//   register <aumid> <parts>     the bare executable's own per-user registration; parts, comma-separated: protocol,
//                                file (Open with only), default (the file type's default too), aumid (the
//                                AppUserModelId key), activator (its CustomActivator and the COM server), shortcut (the
//                                Start menu shortcut with the AUMID and the activator), entry (installed apps)
//   unregister <aumid>           removes all of it
//   toast <aumid> <mode> <tag>   a notification through hand-written WinRT COM; mode protocol (a click opens the app's
//                                link) or com (a click calls the activator)
//   serve <seconds>              the app running: the activator's class object registered, waiting for clicks
//   -ToastActivated / -Embedding started by COM for a click while not running: serves for 20 s
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using RegProbe;

var exe = Environment.ProcessPath ?? "";
Log.Write(new()
{
    ["event"] = "start",
    ["args"] = string.Join(" | ", args),
    ["exe"] = exe,
    ["package"] = Identity.PackageFullName() ?? "",
    ["user"] = Environment.UserName,
    ["admin"] = Identity.IsAdministrator().ToString(),
});

switch (args)
{
    case ["register", var aumid, var parts]:
    {
        var clock = Stopwatch.StartNew();
        var written = Registration.Register(exe, aumid, parts.Split(','));
        Log.Write(new() { ["event"] = "registered", ["ms"] = clock.Elapsed.TotalMilliseconds.ToString("0.0"), ["written"] = written });
        return 0;
    }

    case ["unregister", var aumid]:
    {
        var clock = Stopwatch.StartNew();
        var removed = Registration.Unregister(aumid);
        Log.Write(new() { ["event"] = "unregistered", ["ms"] = clock.Elapsed.TotalMilliseconds.ToString("0.0"), ["removed"] = removed });
        return 0;
    }

#if TOAST
    case ["toast", var aumid, var mode, var tag]:
    {
        var clock = Stopwatch.StartNew();
        var outcome = Toasts.Show(aumid, mode, tag);
        Log.Write(new() { ["event"] = "toast", ["ms"] = clock.Elapsed.TotalMilliseconds.ToString("0.0"), ["mode"] = mode, ["tag"] = tag, ["outcome"] = outcome });
        return 0;
    }

    case ["serve", var seconds]:
        ToastActivator.Serve(TimeSpan.FromSeconds(int.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture)));
        return 0;

    case [.., "-ToastActivated"] or [.., "-Embedding"]:
        ToastActivator.Serve(TimeSpan.FromSeconds(20));
        return 0;
#endif

    case ["wait", var seconds]:
        Thread.Sleep(TimeSpan.FromSeconds(int.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture)));
        return 0;

    default:
        return 0;
}

namespace RegProbe
{
    internal static class Log
    {
        public static void Write(Dictionary<string, string> fields)
        {
            // In the guest, C:\spar\out; on the host only a folder the caller names, never the developer's own profile.
            var folder = Environment.GetEnvironmentVariable("REGPROBE_LOG") ?? @"C:\spar\out";
            Directory.CreateDirectory(folder);

            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("time", DateTimeOffset.Now.ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture));
                writer.WriteNumber("pid", Environment.ProcessId);
                foreach (var (name, value) in fields)
                {
                    writer.WriteString(name, value);
                }

                writer.WriteEndObject();
            }

            var line = Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
            for (var attempt = 0; attempt < 40; attempt++)
            {
                try
                {
                    File.AppendAllText(Path.Combine(folder, "launches.jsonl"), line);
                    return;
                }
                catch (IOException)
                {
                    Thread.Sleep(50);
                }
            }
        }
    }
}
