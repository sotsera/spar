# Spike: the MSIX's second launch and the black-box fixture

Why the black-box fixture could not start the Notebook's MSIX by its path while another instance ran (decision "The
Notebook and the exit's proof: the implementation's choices (M4a step 9)", item 7; `docs/evidence/m4a-exit.md`), and
whether a second launch from the Start menu hands over to the running instance.

Run on 2026-12-04 in Windows Sandbox (guest build 10.0.26100.10021, no network, the user session through `wsb connect`)
from Windows 11 Pro 10.0.26320, with the Notebook's 2.0.0 MSIX as `tests/Spar.SandboxTests` published and signed it
(its certificate in the guest's `LocalMachine\TrustedPeople`). `run.ps1` drives `wsb`; `guest.ps1` installs the package
and runs `Probe` (NativeAOT), which starts a first instance one way, waits for its `ui-ready` line, starts a second
another way with one argument, and reads the result, the process's package identity and job membership, its exit
code and the first instance's log. Raw output in `results/` (`probe.txt`, `host.txt`, and the app log's relaunch,
`ui-ready` and exit lines in `app-log-excerpt.txt`). The whole guest run took 100 s.

## What starts and what is refused

The ways of starting (`Probe/Launcher.cs`): **Shell** is Explorer's `shell:AppsFolder\<family>!App`, as the Start menu
activates the app; **Plain** is `CreateProcess` with nothing added; **Job**, **JobWithoutLimits** and **JobBreakawayOk**
put the process in a new job at creation (`PROC_THREAD_ATTRIBUTE_JOB_LIST`: kill on close as the fixture does, no
limits, kill on close with breakaway allowed); **Handles** inherits two pipes through `PROC_THREAD_ATTRIBUTE_HANDLE_LIST`;
**Environment** passes an explicit environment block; **Fixture** is the job list, the handle list and the block
together, as `AppProcess` does; **AssignAfter** creates the process suspended with no attribute, assigns it to the
kill-on-close job (`AssignProcessToJobObject`) and resumes it.

| Second launch, while a first instance runs | first by Shell | first by Plain | first by Fixture |
|---|---|---|---|
| Plain | hands over, exit 0 | hands over, exit 0 | hands over, exit 0 |
| Job | **0xC0070005** | **0xC0070005** | **0xC0070005** |
| JobWithoutLimits | **0xC0070005** | **0xC0070005** | **0xC0070005** |
| JobBreakawayOk | **0xC0070005** | **0xC0070005** | **0xC0070005** |
| Handles | hands over, exit 0 | hands over, exit 0 | hands over, exit 0 |
| Environment | hands over, exit 0 | hands over, exit 0 | hands over, exit 0 |
| HandlesAndEnvironment | hands over, exit 0 | hands over, exit 0 | hands over, exit 0 |
| Fixture | **0xC0070005** | **0xC0070005** | **0xC0070005** |
| AssignAfter | hands over, exit 0 | hands over, exit 0 | hands over, exit 0 |
| Shell | hands over | hands over | hands over |

Alone (no instance running), Plain, Job, Fixture and AssignAfter each started to `ui-ready` (573–933 ms after the
call), as the step 9 runs had shown for the fixture.

1. **The cause is the job list.** `CreateProcess` with `PROC_THREAD_ATTRIBUTE_JOB_LIST` fails with -1073283067
   (0xC0070005) for the packaged executable whenever another process of the package runs, whatever the first was
   started by and whatever the job's limits; the handle list and the environment block play no part. Every process the
   probe started by path got the package's identity (`GetPackageFamilyName`: `com.example.Notebook_qs3km3cnp06jc`) and
   was already in a job, the probe itself in none (of the Shell-started instances, one read "not in a job", probably
   read before the shell's activation had placed it): Windows puts a packaged process in a job of the package's, and the
   job list given at creation is refused while that job has a process (observed; Microsoft's documentation of the
   attribute does not describe this case, so the mechanism is inferred).
2. **Assigning the job after creation works.** Created suspended, assigned with `AssignProcessToJobObject` (it
   succeeded every time, nesting the fixture's job with the package's), then resumed, the second instance started and
   handed over in all three cases. Not checked: that the nested job's kill-on-close ends the packaged app and its
   WebView2 processes when its handle closes (the probe killed every Notebook itself after each case).
3. **A second launch from the Start menu hands over.** With the first instance started by Shell, Plain or Fixture, a
   Shell launch added the first instance's line "relaunch with 0 arguments: window shown, foreground refused", no new
   `ui-ready`, and one Notebook process remained. Every by-path second launch that started logged "exit 0 (handed to
   the running instance)" in 1.9–2.2 ms and "relaunch with 1 arguments: window shown" in the first.
4. The Notebook has no relaunch handler of its own: after "window shown" its log says "A relaunch with 1 arguments: the
   app has no relaunch handler", as designed.

## Proposal

Change `AppProcess.Create` (in `Spar.Testing`) from the job list to: create suspended (`CREATE_SUSPENDED`), assign to
the job, resume; on a failed assignment, terminate the suspended process and throw. The handle list stays. A suspended
process runs no code before the assignment, so nothing it starts escapes the job; the one new window is a test process
that dies between `CreateProcess` and `AssignProcessToJobObject`, which leaves a suspended process outside any
kill-on-close job. Then re-enable the hand-over test in the MSIX run (`samples/Notebook.EndToEndTests/Sandbox/InstallTests.cs`)
and check, in the Sandbox job, that closing the fixture's job still ends the MSIX app's whole tree.

Not taken: an MSIX app execution alias (the by-path launch already gets the package's identity, so an alias changes
nothing for the fixture); leaving the hand-over test out (the cause is the fixture's, not the package's).

## Outcome

Taken (decision "The black-box fixture assigns its job after creation"). `AppProcess` creates suspended, assigns and
resumes, and the MSIX's black-box run is all seven tests again. In the Sandbox run `20261204-122713` they passed in
parallel in 11.4 s. The open point of finding 2 is checked by `InstalledNotebook.KilledRunnerEndsTheAppAsync`: with the
installed MSIX's 7 processes in the fixture's job, killing the test process that held it ended all of them within
34 ms (`docs/evidence/m4a-exit.md`, fourth run).
