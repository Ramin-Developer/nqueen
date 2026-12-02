# NuGet package upgrade assessment

> Historical assessment for a completed upgrade; consult `Directory.Packages.props` and
> `docs/ROADMAP.md` for current versions and project state.

_Mode: **quick assessment** — package API diffs only; no per-project source scan was run._

## Recommended versions

- **Microsoft.Extensions.DependencyInjection**: **10.0.14** (unified across 2 project(s)).
- **Microsoft.Extensions.Hosting**: **10.0.14** (unified across 2 project(s)).
- **Microsoft.VisualStudio.DiagnosticsHub.BenchmarkDotNetDiagnosers**: **18.12.37802.2** (unified across 1 project(s)).

## Public API changes

> **Types moved (namespace changed) are not removals.** A moved type keeps its name and members;
> the fix is a `using`-directive change, not a rewrite. Do not treat a moved type as deleted.

- **Microsoft.Extensions.DependencyInjection**: no source-breaking public API changes detected — see [`apidiff/Microsoft.Extensions.DependencyInjection.apidiff.md`](apidiff/Microsoft.Extensions.DependencyInjection.apidiff.md).
- **Microsoft.Extensions.Hosting**: no source-breaking public API changes detected — see [`apidiff/Microsoft.Extensions.Hosting.apidiff.md`](apidiff/Microsoft.Extensions.Hosting.apidiff.md).
- **Microsoft.VisualStudio.DiagnosticsHub.BenchmarkDotNetDiagnosers**: no source-breaking public API changes detected — see [`apidiff/Microsoft.VisualStudio.DiagnosticsHub.BenchmarkDotNetDiagnosers.apidiff.md`](apidiff/Microsoft.VisualStudio.DiagnosticsHub.BenchmarkDotNetDiagnosers.apidiff.md).

## Breaking-change findings

- Version divergence findings (Pkg.0003): 0
- Requested-version-unsupported findings (Pkg.0002): 0

- Quick mode does not scan source, so there are no per-line `PkgApi` usage findings. Review the
  per-package API diffs above and rely on build errors during execution to pinpoint affected code.
- A full code scan can locate the exact source location of every breaking-change usage across the repo.
  It is opt-in and slower — re-run the assessment with `fullScan=true` only if the user requests it.

## Next steps

1. Proceed to planning to triage the API changes above and plan the code fixes (if any).

