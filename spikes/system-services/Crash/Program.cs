// Spike (M3f): which failures a NativeAOT executable can record before it ends. See ../RESULTS.md.
//   Crash <mode> <out folder> [handler-false|handler-true]
// Modes: main, thread, pool, task (an unobserved faulted task), callback (an exception thrown inside a callback that
// native code calls), stack (a stack overflow), failfast, fault (a native access violation), abort (libc abort),
// clean (returns 0). Each run writes <mode>.start first; AppDomain.UnhandledException writes <mode>.ue.txt, the .NET
// 10 handler (ExceptionHandling.SetUnhandledExceptionHandler, when asked) <mode>.ueh.txt, ProcessExit <mode>.exit.txt.
// The caller records the exit code and how long the process took to end.
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace CrashSpike;

internal static unsafe class Program
{
    private static string _mode = "";
    private static string _folder = "";
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    private static int Main(string[] args)
    {
        _mode = args[0];
        _folder = args[1];
        var handler = args.Length > 2 ? args[2] : "";
        Directory.CreateDirectory(_folder);
        Write("start", $"pid {Environment.ProcessId} {RuntimeInformation.OSDescription} handler={handler}");

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Write("ue", $"{Clock.ElapsedMilliseconds} ms terminating={e.IsTerminating} thread={Environment.CurrentManagedThreadId} {e.ExceptionObject}");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Write("exit", $"{Clock.ElapsedMilliseconds} ms");
        TaskScheduler.UnobservedTaskException += (_, e) => Write("unobserved", $"{Clock.ElapsedMilliseconds} ms {e.Exception.GetType().Name}");

        if (handler is "handler-false" or "handler-true")
        {
            var answer = handler == "handler-true";
            ExceptionHandling.SetUnhandledExceptionHandler(exception =>
            {
                Write("ueh", $"{Clock.ElapsedMilliseconds} ms returns {answer} thread={Environment.CurrentManagedThreadId} {exception.GetType().Name}: {exception.Message}");
                return answer;
            });
        }

        switch (_mode)
        {
            case "main":
                throw new InvalidOperationException("Thrown on the main thread.");
            case "thread":
                var thread = new Thread(() => throw new InvalidOperationException("Thrown on a thread of its own."));
                thread.Start();
                thread.Join();
                Thread.Sleep(2000);
                Write("survived", "the main thread went on");
                return 0;
            case "pool":
                ThreadPool.QueueUserWorkItem(_ => throw new InvalidOperationException("Thrown on a pool thread."));
                Thread.Sleep(3000);
                Write("survived", "the main thread went on");
                return 0;
            case "task":
                StartFaultedTask();
                for (var i = 0; i < 5; i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    Thread.Sleep(100);
                }

                Write("survived", "the main thread went on");
                return 0;
            case "callback":
                CallBack();
                Write("survived", "the callback's caller went on");
                return 0;
            case "stack":
                Recurse(0);
                return 0;
            case "failfast":
                Environment.FailFast("FailFast from the spike.");
                return 0;
            case "fault":
                Fault();
                return 0;
            case "abort":
                Abort();
                return 0;
            case "clean":
                return 0;
            default:
                return 2;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StartFaultedTask() => _ = Task.Run(() => throw new InvalidOperationException("A faulted task nobody awaits."));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Recurse(int depth)
    {
        Span<byte> pad = stackalloc byte[256];
        pad[0] = (byte)depth;
        return Recurse(depth + 1) + pad[0];
    }

    [UnmanagedCallersOnly]
    private static int ThrowingCallback(nint a, nint b) => throw new InvalidOperationException("Thrown inside a native callback.");

    private static void CallBack()
    {
        if (OperatingSystem.IsWindows())
        {
            EnumWindows(&ThrowingCallback, 0);
            return;
        }

        var items = stackalloc int[4] { 3, 1, 2, 0 };
        qsort(items, 4, 4, (delegate* unmanaged<nint, nint, int>)(delegate* unmanaged<nint, nint, int>)&ThrowingCallback);
    }

    // A real access violation inside native code (memset to address 8). A raised signal or a software exception is not
    // one: NativeAOT's handler let raise(SIGSEGV) return, and the process went on.
    private static void Fault()
    {
        if (OperatingSystem.IsWindows())
        {
            win_memset(8, 1, 8);
            return;
        }

        memset(8, 1, 8);
    }

    private static void Abort()
    {
        if (OperatingSystem.IsWindows())
        {
            win_abort();
            return;
        }

        abort();
    }

    private static void Write(string kind, string text)
    {
        var path = Path.Combine(_folder, $"{_mode}.{kind}.txt");
        File.AppendAllText(path, text + Environment.NewLine);
    }

    [DllImport("user32.dll")]
    private static extern int EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint parameter);

    [DllImport("kernel32.dll")]
    private static extern void RaiseException(uint code, uint flags, uint count, nint* arguments);

    [DllImport("ucrtbase.dll", EntryPoint = "memset")]
    private static extern nint win_memset(nint destination, int value, nuint count);

    [DllImport("ucrtbase.dll", EntryPoint = "abort")]
    private static extern void win_abort();

    [DllImport("libc")]
    private static extern void qsort(void* items, nuint count, nuint size, delegate* unmanaged<nint, nint, int> compare);

    [DllImport("libc")]
    private static extern nint memset(nint destination, int value, nuint count);

    [DllImport("libc")]
    private static extern int raise(int signal);

    [DllImport("libc")]
    private static extern void abort();
}
