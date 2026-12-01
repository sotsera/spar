# M3f: system and diagnostics

The slice's evidence, step by step (plan, M3f; decisions "M3f's decide-first questions" and "M3f: the system-services
spike's proposals"). The spike's own record is `spikes/system-services/RESULTS.md`.

## Log rotation, crash records, `IAppHealth` and `diagnostics.collect()` (step 1)

Built: the log file's rotation during the run (`src/Spar/Logging/LogFile.cs`, `LoggingOptions.Rotation`); crash
records, the run mark and `IAppHealth` (`src/Spar/Health/`), installed by both desktop hosts; `spar.Folders(f =>
f.Crashes(…))` and `SparFolders.Crashes`; Spar's own zip writer; the host command `spar.collectDiagnostics` and the
SDK's `diagnostics.collect()` (`src/Spar.Client/src/diagnostics.ts`), with its page-test fake. WindowHost ends itself on
request (`--crash-on-request`, then a `crash-request` file) for the black-box crash test. `docs/app-model.md` 3.13
describes it; `IAppHealth` left the planned stand-ins.

Choices made while building (for the M3f record):
- **The run mark stays after a clean exit,** saying `"ended": true`, instead of being removed: the next start needs the
  previous run's id and start to tell which records are new (`LastCrash`). An unended mark with no record of that run
  becomes the "ended unexpectedly" record, timed at the run's log's last write when that is after its start.
- **`LastCrash`** is the newest record of the previous run (by its run id) or one written by another process of the app
  since that run started (a relaunch); with no mark at all (a test run), the newest record.
- **A session end marks the run ended** (Windows may end the process once `WM_ENDSESSION` returns; Linux after its
  signal), so a logoff is not taken for a crash. "Exit now" from the shutdown prompt and a killed process leave the mark
  unended: the next start records them as ended unexpectedly.
- **Every process installs the crash handler,** a relaunch included; only the lock's holder writes the mark and rotates.
  The test host installs neither: the handler belongs to the process, which the tests share.
- **Rotation is checked before each batch** against the file's size on the disk, so other processes' lines count. A file
  that cannot be renamed (another program holds it without sharing deletion) is appended to and tried again after
  another tenth of the size. **Two files at least** (`Rotation(files: 2…100, megabytes: 1…1024)`): with one, rotating
  would be deleting the file under the other processes, which Windows keeps until they close it.
- **The loopback host** (Development only) passes the rotation but does not rotate: it holds no single-instance lock.
- **The zip** names its entries `logs/app.log`, `logs/app.N.log`, `crashes/…` (the run mark included), `logging.json`
  and `about.json` (app id, versions, OS, runtime, architecture, engine, time, and the bytes of the data, logs, crashes,
  cache and profile folders). Only those files are opened, so nothing else of the app's folders can reach it.
- **The page's errors** for `diagnostics.collect()` are the save dialog's and the write's that can happen, and
  `notAllowed` without a user's action: `DiagnosticsError` in the SDK (its `accessDenied` has a `path` from the dialog,
  none from the write). The dialog's title is optional; its filter is "Zip archive" (`*.zip`).
- **The engine's version** comes from the Runtime check on Windows (`WebView2 Runtime …`) and from WebKitGTK's version
  functions on Linux (`WebKitGTK …`).

Checked:
- **Unit tests** (`tests/Spar.Tests/Health/`, 19): rotation (a file not allowed to rotate grows; an allowed one rotates
  during the run and keeps its count, the newest lines first; a file over the size at start rotates with the first
  batch; another writer's line after the rotation is kept; the option's bounds), six runs in a row; crash records (a
  first start, an unended mark recorded as ended unexpectedly and not again after a clean end, a recorded exception not
  recorded twice, the thread and versions, the 10 kept, a test run's `Load`, the handler's record then log line, the
  JSON fields, the crashes folder's default and override); the zip (read back by `ZipArchive`: names, UTF-8, contents,
  CRC-32, compression, the time; the entries and nothing else, with the log open for appending; `CollectAsync` into a
  writable grant and refused by a read-only one; the page command refused without a user's action, then saved through
  the save dialog; the suggested name). The whole of `Spar.Tests` on Windows: 1,139 passed, 17 skipped; on Linux (WSL,
  the solution without window and black-box tests): 1,695 passed, 72 skipped.
- **SDK tests** (`test/diagnostics.test.ts`, 4): the request with the user's action read at the call and the title, the
  saved file, `notAllowed`, a dialog's and a write's `accessDenied`, the page-test fake. The whole SDK: 509 tests, the
  type check with TypeScript 6 and 7.
- **Black box on the real hosts** (`CrashRecordWindowTests`, WindowHost's Production executable): an exception on a
  thread of its own writes its record (exception, thread, details) and log line; a FailFast writes nothing and the next
  start records it as ended unexpectedly; a clean exit marks the run ended. Linux in WSL: passed, with the black-box
  fixture's and the session end's tests 26 of 27 (`An_invoke_as_the_first_action_after_the_launch_lands` once: the
  button had no AT-SPI Action interface yet; it passed alone twice). Windows in Windows
  Sandbox's user-session lane, published with NativeAOT: passed, the first run's exit `0xC0000409`; the Sandbox suite
  45 of 45. On Windows outside the Sandbox, the start-up, single-instance, session-end and black-box tests: 38 of 38.
- **`docs/app-model.md`** through stand-ins and real Spar, with `IAppHealth` out of the planned stand-ins.
- **Build tests** (a clean copy, the NativeAOT harness): 8 of 8.

Not checked: the zip's cost to an executable against the harness budget (the spike measured about 95 KB for
`DeflateStream`); a crash on the UI thread inside a native callback on the real hosts (the spike's console executable
showed it recorded); rotation with two real processes of the app; a session end's mark on a real logoff.
