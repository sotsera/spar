using System.Diagnostics;
using Spar.Machine;
using Spar.Testing;
using WireShapes.Tests;
using static Spar.Testing.SparAssertions;

namespace Spar.WindowTests;

/// <summary>
/// M3f's budgets from the spike where a number matters (decision "M3f's decide-first questions", item 11): a page saved
/// as a PDF through the page's <c>print.toPdf()</c> (the save dialog is the test's, so the time is the engine's print
/// and the grant's write), and the cost of one resource-usage sample of the app's own process and, on Linux, of WebKit's
/// processes, which are the test process's children. Recorded, never asserted.
/// </summary>
public sealed partial class BudgetTests
{
    [Fact]
    public async Task A_PDF_of_the_page_and_a_resource_sample()
    {
        await using (var host = await HostPage.OpenAsync())
        {
            var folder = Directory.CreateDirectory(Path.Combine(Results.Artifacts, "window-tests", "pdf-budget", Guid.NewGuid().ToString("N")[..12])).FullName;
            var times = new List<double>();
            try
            {
                for (var run = 0; run < 10; run++)
                {
                    var name = $"page-{run}.pdf";
                    host.App.FileDialogs.Choose(Path.Combine(folder, name));
                    var started = Stopwatch.GetTimestamp();
                    await host.ClickAsync("Save as PDF");
                    await Expect(host.Page.Locator("#print-status")).ToHaveTextAsync($"Printing: saved {name}");
                    times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                }
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }

            Budgets.Record("M3f: a page saved as an A4 PDF through print.toPdf (test's save dialog)", Budgets.Summary(times));
        }

        var app = new HostMemory(OperatingSystem.IsLinux() ? new Linux.SystemServices.WebKitProcesses() : null);
        var sample = new MemorySample();
        app.Read(sample);
        const int Samples = 10_000;
        var timer = Stopwatch.StartNew();
        for (var index = 0; index < Samples; index++)
        {
            app.Read(sample);
        }

        var perSample = timer.Elapsed.TotalMicroseconds / Samples;
        var what = OperatingSystem.IsLinux() ? $"the app process and {sample.Engine.Count} WebKit processes" : "the app process";
        Budgets.Record("M3f: one resource-usage sample", $"{perSample:0.0} µs ({what}, {Samples} samples)");
    }
}
