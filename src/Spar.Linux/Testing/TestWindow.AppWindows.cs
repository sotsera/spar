using Spar.AppWindows;

namespace Spar.Linux.Testing;

internal sealed partial class TestWindow
{
    /// <summary>
    /// The app's other windows in a test (decision "M3d's decide-first questions", item 9): each a test window of its own,
    /// on the test display, on the main window's ephemeral session (an app's windows share theirs) with a web context of
    /// its own, and the page driver the testing layer made for it through <see cref="SparTestWindowRequest.ForAppWindow"/>.
    /// </summary>
    private sealed class AppWindowsOfTest(TestWindow main) : IAppWindowHost
    {
        public async Task OpenAsync(OpenWindow window, CancellationToken cancellationToken)
        {
            if (main._request.ForAppWindow is not { } forAppWindow)
            {
                throw new InvalidOperationException("This test reaches only the app's main window.");
            }

            var (request, attach) = forAppWindow(window.Kind, window.Id);
            var other = new TestWindow(main._process, main._app, main._running, request, window, main._windowSet, main);
            attach(other);
            main._process.Ui.Post(
                () =>
                {
                    main._others.Add(other);
                    _ = other.StartAsync();
                },
                "test window " + window.Id);
            await other.Opened.WaitAsync(cancellationToken);
        }

        /// <summary>A single-instance kind opened again: its window is presented, under the input hold as when it was shown.</summary>
        public void Focus(OpenWindow window) => main._process.Ui.Post(
            () => _ = main._process.Input.ShowAsync(
                () => main._others.FirstOrDefault(other => other._kindWindow?.Id == window.Id)?._window?.Focus()),
            "test window focus");

        public void Close(OpenWindow window) => main._process.Ui.Post(
            () => _ = main._family.Find(window.Id)?.TeardownAsync(0),
            "test window closeWith");
    }
}
