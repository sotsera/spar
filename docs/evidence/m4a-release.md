# M4a step 8: Spar's own packages and the release workflow

Decisions "Spar's own packages: the user's choices (M4a step 8)" and "Spar's own packages: the implementation's
choices (M4a step 8)". Run on 2026-12-03 on the Windows development machine, from the `m4` branch with the step's
changes in the working tree.

## The release's pack, locally

The workflow's `Pack` step by hand: the TypeScript SDK already built, then `dotnet pack src/<project>/<project>.csproj
-c Release -p:Version=0.1.0-preview.1 -p:ContinuousIntegrationBuild=true -o artifacts/release-dry-run/packages` for
the ten projects in the workflow's order: 25.9 s with the builds warm.

| Package | `.nupkg` bytes | `.snupkg` bytes |
|---|---:|---:|
| Spar | 372,118 | 103,476 |
| Spar.Windows | 285,382 | 434,523 |
| Spar.Linux | 202,053 | 80,672 |
| Spar.Loopback | 39,079 | 21,276 |
| Spar.OpenTelemetry | 12,712 | 11,731 |
| Spar.Testing | 261,086 | 244,038 |
| Spar.Testing.Browser | 9,100 | 14,513 |
| Spar.Sdk | 4,399,113 | none (no build output of its own) |
| Spar.Templates | 33,991 | none |
| Spar.Tool | 1,236,507 | 138,162 |

`Spar.Windows`'s nuspec, for one: id, `0.1.0-preview.1`, authors `Sotsera`, licence expression `MIT` (with nuget.org's
licence URL), readme `README.md`, project URL `https://github.com/sotsera/spar`, copyright, tags, and
`<repository type="git" url="https://github.com/sotsera/spar" branch="refs/heads/m4" commit="bcae6b2…" />`; its
dependency on `Spar` at the same version.

## The check

`dotnet run eng/check-packages.cs -- artifacts/release-dry-run/packages 0.1.0-preview.1 <HEAD>`:

| Run | Result |
|---|---|
| First run | 1 failure: `Spar.Tool`'s `tools/net11.0/any/Spar.Tool.pdb` inside the package. A .NET tool package keeps its PDB there for its stack traces, so the check now allows the tool's own. |
| The same packages | 18 files: 10 Spar assemblies deterministic, 8 symbol files with SourceLink to `raw.githubusercontent.com/sotsera/spar/<HEAD>/` and only `/_/` or embedded `obj/` paths; 0 failures, exit 0 |
| Version `0.1.0-preview.2` | every file reported missing or foreign, exit 1 |
| Commit `0123456789abcdef` | 18 failures: each nuspec's repository commit and each symbol file's SourceLink, exit 1 |
| `Spar` built with `--no-incremental` and without `ContinuousIntegrationBuild`, packed alone | "a source path from the build machine, E:\…\src\Spar\Actions\ActionCommands.cs" (path shortened here), exit 1 |

## Deterministic builds

`dotnet build src/Spar.Windows -c Release --no-incremental -p:Version=0.1.0-preview.1 -p:ContinuousIntegrationBuild=true`
twice: `Spar.dll` (SHA-256 `FDAE47F35C969F07…`) and `Spar.Windows.dll` (`5D574568E5B1A8F9…`) identical both times.

## The package tests

`dotnet test --project tests/Spar.PackageTests` on Windows, its consumers built from the ten packages packed with the
new metadata (readme, licence, symbol packages beside them in the feed): 50 passed, 7 skipped (the Linux-only
tests), 0 failed, in 203 s.

## Not verified here

- The workflow on GitHub: its YAML, the dry run on a pull request (the `pack` job on `ubuntu-latest`), the tag's
  checks, and `NuGet/login` with a real trusted-publishing policy. The dry run runs with the next pull request; the
  publish needs the user's nuget.org account, policy, environment and tag.
- The packages from Linux compared with those from Windows (the workflow packs on Linux only).
- nuget.org's own validation of the packages and of the symbol packages, which happens at the first push.
