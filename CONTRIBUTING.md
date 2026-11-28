# Contributing

## Scope

EventExport reads existing `.nettrace`, `.etl`, and `.evtx` files offline. Keep input read-only, output bounded, and file publication atomic. Do not add live collection, uploads, or customer traces to the product. Tests generate a short EventPipe capture in the test process, synthetic ETL data, and temporary local Application-log EVTX exports; never commit those captures.

This repository begins with a curated, history-free product snapshot. Its internal project and test directory names use `EventExport`; the published package ID and command are `dotnet-event-export`. Change command or output contracts only with tests, README updates, and a changelog entry.

## Build and test

Use a stable .NET 10 SDK to build the `.slnx` solution, plus a .NET 8 runtime to run the tests and tool on their target framework. `global.json` selects the latest installed stable .NET 10 feature band, and CI installs both SDK versions. The tool sets `RollForward=Major`, so also check it on the newest runtime before changing runtime-sensitive code: `$env:DOTNET_ROLL_FORWARD='LatestMajor'; dotnet test EventExport.slnx --configuration Release --no-build; Remove-Item Env:DOTNET_ROLL_FORWARD`. To confirm which runtime the test host loaded, add `--diag <dir>/log.txt` and read `Runtime location:` in the host log. From the repository root:

```powershell
dotnet restore EventExport.slnx --locked-mode
dotnet build EventExport.slnx --configuration Release --no-restore
dotnet test EventExport.slnx --configuration Release --no-build
dotnet pack src/EventExport/EventExport.csproj --configuration Release --no-build
```

To check the Windows coverage floor locally, run the test project with `--collect:"XPlat Code Coverage" --results-directory TestResults`, then run `pwsh -NoProfile -File eng/Assert-Coverage.ps1 -ResultsDirectory TestResults -MinimumLinePercent 85 -MinimumBranchPercent 73`. The script requires exactly one Cobertura report; clear or use a fresh results directory before collecting again. CI always collects coverage on the Linux job for visibility. That job runs on the self-hosted runner in the private repository and on a GitHub-hosted runner in a public one; the workflow chooses by repository visibility, so a public repository can never select a self-hosted runner. The macOS EventPipe lane and Windows ETL/EVTX lane, including the Windows coverage floor, run only when the repository variable `ENABLE_HOSTED_CI` is set to `true`; they are disabled by default in the private repository and enabled on the public mirror. Raise the floor when tests increase verified behavior; it is a regression guard, not a claim of complete coverage.

`dotnet pack` packages everything in `src/EventExport/bin/<config>/net8.0/publish/`, including files left by an older build. A working tree that built before the `NetTraceInspect` rename, for example, packs `NetTraceInspect.dll`, `.exe`, `.deps.json`, and `.runtimeconfig.json` next to `EventExport.dll`. Delete `src/EventExport/bin` and `src/EventExport/obj` before packing anything you intend to share. CI starts from a clean checkout, and its **Verify package contents** step rejects such a package.

Smoke-test the exact package in an isolated tool directory:

```powershell
$version = dotnet msbuild src/EventExport/EventExport.csproj -getProperty:Version
dotnet tool install --tool-path .tool --add-source artifacts dotnet-event-export --version $version
./.tool/dotnet-event-export --help
```

Remove `.tool/` after testing. `.github/workflows/dotnet.yml` repeats locked restore, build, tests, package install, and command smoke testing on Linux. When `ENABLE_HOSTED_CI=true`, it also verifies the EventPipe path on macOS and runs the full test suite with ETL/EVTX integration and the coverage floor on Windows. Submit changes on a short-lived topic branch and require all enabled CI checks to be green before merging.

If GitHub-hosted Actions cannot start, run the Linux build job locally with `act` and Docker using an Ubuntu image with Node, Git, and a shell. For example, on a machine with the `git-self-hosted-runner:local` image:

```powershell
act pull_request --job build-test-pack -P ubuntu-latest=git-self-hosted-runner:local --pull=false --container-options '--user 0:0'
```

The root override lets `actions/setup-dotnet` install SDKs in the container; it is for this local image, not a change to CI permissions. Run the Windows integration tests and coverage check directly on Windows as shown above: `act`'s Linux container does not emulate `windows-latest`. Local success does not replace required remote checks, and a billing-blocked GitHub job still needs a rerun once the account permits it.

With `act` 0.2.89, the build job passes restore, build, and tests but stops at `actions/upload-artifact@v7`: the local artifact server does not understand its `mime_type` request. This is a runner limitation, not a test failure. Check the remaining dependency audit, `dotnet pack`, and installed-tool smoke test directly on the host; do not downgrade the pinned CI action solely to make `act` pass. The `source-security` job runs to completion under `act`.

## Security and mirror preparation

These instructions apply to the private canonical development repository. Its security scripts and configuration are intentionally absent from public source mirrors. The selected template security surface is recorded there in `.template-adoption.json`; this is **partial adoption**, not inheritance from a Git parent or a claim of full template parity. Install local checks with `pre-commit install --install-hooks --hook-type pre-commit --hook-type pre-push`. The commit checks reject local environment files, detect private keys, and scan text for PII. The push checks scan the working tree with Gitleaks and block direct public GitHub pushes; unknown repository visibility fails closed. Private CI replays the source checks and Gitleaks scan in `.github/workflows/security.yml`.

Publishing has two separate steps: preparing a **local** review copy, then delivering it. `.publish-config.json` sanctions one public source mirror, `https://github.com/jagilber-org/event-export`, delivered as a pull request; direct (force-push) publishing stays disabled. Before preparing a copy, review `.publish-exclude`, ensure the working tree contains no unexpected untracked files (the copy is taken from the working tree, not from Git), and run the local checks. From the repository root:

```powershell
pre-commit run --all-files
pre-commit run gitleaks-pre-push --all-files --hook-stage pre-push
pwsh -NoProfile -File scripts/New-CleanRoomCopy.ps1 -LocalPath C:\path\outside\repo\event-export-review
```

Preparation refuses a nonempty review destination, strips excluded private paths, checks the local output for PII, credentials, and private references, and writes a content manifest with a per-file inventory. It **does not push**. Review every file and the manifest in the output directory; neither a passing scan nor an exclusion list is authorization to publish. Do not reuse the development Git history for the public mirror. Template updates require a reviewed delta from the pinned version rather than a wholesale replacement of .NET-specific CI.

Delivery is a separate, owner-authorized step. It clones the mirror's `main`, replaces the tree with the reviewed copy on a `publish/` branch, and opens a pull request there, so the mirror keeps its own history and each publication is one reviewable diff:

```powershell
pwsh -NoProfile -File scripts/Publish-ToMirror.ps1 -SourcePath C:\path\outside\repo\event-export-review -RemoteUrl https://github.com/jagilber-org/event-export -CreatePR
```

If something that should not be public reaches the mirror, removing it from `main` is not enough: earlier commits, tags, `publish/` branches, and pull-request refs still hold it. Rotate any exposed credential first, then replace the mirror's history or recreate the mirror.

## Release checklist

No package publish workflow exists yet (see [Public release prerequisites](#public-release-prerequisites)). Until one does, prepare a release candidate as follows:

1. On a topic branch, set `<Version>` in `src/EventExport/EventExport.csproj`. Bump the minor version for any new capability token, option, or output field, and never reuse a version for different behavior: consumers otherwise have to fall back to capability probing, as they must for the two 0.8.0 builds.
2. Move `CHANGELOG.md` entries from `[Unreleased]` to a dated `[x.y.z]` heading.
3. If `packages.lock.json` changed a redistributed package or version, update `THIRD-PARTY-NOTICES.md`.
4. Check that `README.md`, `src/EventExport/PACKAGE.md`, `docs/architecture.md`, and `--help` agree for every changed option, format, field, exit code, or capability token.
5. Merge through a pull request with all enabled checks green. Prefer a run with `ENABLE_HOSTED_CI=true`, so that the Windows ETL/EVTX and macOS jobs also run.
6. Take the package from that merge's `event-export-package` artifact rather than a local pack. Install it with `--version x.y.z` and confirm `--version` and the `Capabilities:` line.
7. Tag the merge commit `vx.y.z`.

## Public release prerequisites

The canonical repository and the package are **not public**; the source mirror at `https://github.com/jagilber-org/event-export` is. Before each publication to the mirror, or before changing any repository's visibility, review every file in the prepared copy, run content and dependency scans, enable appropriate GitHub security settings and required CI, and ensure no private artifacts have entered its new history. GitHub branch protection/rulesets on this private repository must be verified under a plan that supports them; a local hook alone is not an enforceable remote policy. Do not copy the earlier development repository's Git history into this one. The proposed nuget.org release needs an owner-controlled Trusted Publishing policy, a protected release environment, a matching immutable version tag on reviewed `main`, and a separately reviewed publish workflow with Linux/Windows validation, exact-package installation, and provenance checks. Never put a NuGet API key or token in source or Git configuration.
