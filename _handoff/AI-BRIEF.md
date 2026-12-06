# Lodestone — Brief for an Incoming AI Agent

You are picking up an in-progress VB.NET project. Read this fully before touching code. Every claim here was verified against the source at 2026-10-23 22:40 Asia/Shanghai.

---

## 1. What this is

An independent Minecraft launcher library in VB.NET + .NET Framework 4.8 with flat config keys and a Loader-style task model. Architectural ideas were informed by other launchers (see ACKNOWLEDGEMENTS.md); no third-party source code is included.

**It is a class library, not a launcher.** 9,225 lines of source across 32 files. It resolves version JSON, installs vanilla and modded versions, launches the game and monitors the process, and can import modpacks. There is no UI and no executable entry point; the deliverable is a DLL.

Do not describe it as "a launcher" to the user. They were told the honest status already.

---

## 2. Build it first, change nothing

Before any edit, prove the build works. A broken baseline makes every later failure ambiguous.

```powershell
cd <project>\Lodestone
$env:MSBuildSDKsPath = "<dotnet sdk>\Sdks"
$env:FrameworkPathOverride = "<v4.8 ref assemblies>"
$env:MSBuildEnableWorkloadResolver = "false"
& "<VS BuildTools>\MSBuild\Current\Bin\MSBuild.exe" Lodestone.Core.vbproj /p:Configuration=Release /v:m /nologo
```

Then the tests:

```powershell
cd tests
& "<same MSBuild>" Lodestone.SmokeTest.vbproj /p:Configuration=Release /v:m /nologo
& ".\bin\Release\Lodestone.SmokeTest.exe"
```

**Acceptance: exit=0 and `=== RESULT: 100 passed, 0 failed ===`.** If that does not match, stop and fix the environment before writing features. Section 7 lists the failure modes seen so far.

Environment prerequisites are three: MSBuild, an SDK directory for `MSBuildSDKsPath`, and .NET Framework 4.8 reference assemblies. The reference assemblies can come from the NuGet package `Microsoft.NETFramework.ReferenceAssemblies.net48` — a full Framework SDK install is not required. On the origin machine these were hand-assembled at non-standard paths, so expect to edit all three paths.

---

## 3. Verified working (do not "fix" these)

| Module | File | Lines |
|---|---|---|
| Download engine | `src\Downloads\Downloader.vb` | 497 |
| Download sources | `src\Downloads\DownloadSource.vb` | 254 |
| Crash analysis | `src\Crash\CrashAnalyzer.vb` | 400 |
| Config system | `src\Settings\SettingDef.vb` + `LayeredSettings.vb` | 369 |
| Task engine | `src\Tasks\TaskEngine.vb` | 232 |
| Account providers | `src\Accounts\AccountProvider.vb` (+ MicrosoftAuth 394, AuthlibAuth 282) | 457 |
| Instance management | `src\Instances\InstanceService.vb` | 240 |
| Command line builder | `src\Launching\LaunchCommandBuilder.vb` | 415 |
| Service locator | `src\Core\ServiceHub.vb` | 123 |
| Version JSON | `src\Versioning\VersionJson.vb` | 533 |
| Version manifest | `src\Versioning\VersionManifest.vb` | 212 |
| Version resolver | `src\Versioning\VersionResolver.vb` | 360 |
| Layout + arguments | `src\Versioning\GameLayout.vb` | 273 |
| Vanilla install | `src\Installer\VanillaInstaller.vb` | 280 |
| Loader install | `src\Installer\LoaderInstaller.vb` | 1175 |
| Natives | `src\Installer\NativesExtractor.vb` | 101 |
| Java discovery | `src\Launching\JavaLocator.vb` | 185 |
| Version bootstrap | `src\Launching\VersionBootstrap.vb` | 123 |
| Launch orchestration | `src\Launching\LaunchService.vb` | 421 |
| Process monitor | `src\Launching\GameProcessMonitor.vb` | 400 |
| Modrinth client | `src\Mods\ModrinthClient.vb` | 393 |
| Mod installer | `src\Mods\ModInstaller.vb` | 385 |
| Modpack reader | `src\Modpacks\ModpackReader.vb` | 441 |
| Modpack installer | `src\Modpacks\ModpackInstaller.vb` | 269 |

Capabilities in detail:

- **Downloads:** multi-source fallback with per-source retry, resume via Range requests (falls back to a full re-download when the server answers 200 instead of 206), SHA1 verification that deletes corrupt output, token-bucket rate limiting, parallel batch with size-weighted aggregate progress.
- **Crash analysis:** three tiers, first tier with a hit wins. Tier 1 has 9 precise signatures, tier 2 has 5 pattern families, tier 3 has weak signals plus exit-code fallback. Output carries cause, confidence, title, advice, and evidence with original line numbers. Custom rules can be registered.
- **Config:** typed keys, value coercion, three-layer inheritance (global → instance → transient), override tracking.
- **Tasks:** weighted progress composition, nesting, cancellation propagation, fail-fast.
- **Java:** directory scanning, major-version detection, requirement table, selection preferring usable runtimes then lowest major version.
- **Instances:** directory scan, loader name parsing (`1.20.1-fabric-0.15.0`), isolation modes controlling mods/config/saves placement.
- **Command line:** full java command line including memory flags, GC preset, classpath, main class, session arguments, window size.
- **Offline account:** works end to end; UUID derived deterministically from the name.

---

## 4. Not implemented — ranked by dependency

Everything that was listed here as absent has since been built and is covered by a self-checking test project. What actually remains:

1. **Multiplayer.** Explicitly out of scope per the user. Do not build it.

Nothing else is outstanding. Prism BlockedMods is implemented: `ModpackInstaller` writes `blockedmods.json` beside the instance when entries cannot be fetched, keeps only the unmatched ones, and deletes the file when nothing is blocked. `VerifyExtra` asserts the write, the entry fields (URL, reason, required-vs-optional) and the delete.

The GUI is built: `Lodestone.Launcher.vbproj` produces a single-file `Lodestone.exe` (WPF window, core library embedded, resolved through `AssemblyResolve`). Build order is Core then Launcher, and `RootNamespace` must stay empty — see `_HANDOFF.md`.

Java runtime selection and provisioning (8 / 17 / 21 / 25) is built and live-verified by `tests\ProbeJavaAll.vb`, which downloads each major from Adoptium, checks the published SHA-256, unpacks it, and runs `java -version` to confirm the binary itself reports that major.

Do not re-add the old entries to this list. Version JSON parsing, vanilla install, asset/object download, natives extraction, account network calls (Microsoft device-code plus XBL/XSTS, and Authlib), modpack installation, and process monitoring all exist and all have tests.

---

## 5. Interfaces you will consume

```
Lodestone.Core       ServiceHub, EventBus
Lodestone.Settings   SettingScope{GlobalOnly,InstanceOnly,Inherit}
                   SettingValueType{Text,Whole,Flag,Fractional,Json}
                   SettingDef, SettingRegistry, LayeredSettings, ISettingStore, MemorySettingStore
Lodestone.Tasks      TaskState{Waiting,Running,Succeeded,Failed,Canceled}
                   GameTask, ActionTask, TaskSequence, TaskRunner, TaskProgressEventArgs
Lodestone.Downloads  SourceKind{Official,Bmclapi,Mirror,Custom}
                   DownloadSource, SourceChain, DownloadSourceRegistry
                   DownloadItem, DownloadResult, Downloader, DownloadFileTask, DownloadBatchTask
Lodestone.Accounts   AccountKind{Offline,Microsoft,AuthlibInjector,Nide}
                   SessionState{Valid,Expired,RequiresLogin,Broken}
                   AccountSession, IAccountProvider, OfflineAccountProvider,
                   MicrosoftAccountProvider, AuthlibAccountProvider, AccountManager
Lodestone.Instances  LoaderKind{Vanilla,Forge,NeoForge,Fabric,Quilt,LiteLoader,OptiFine}
                   IsolationKind{None,Mods,Full}
                   GameInstance, InstanceService
Lodestone.Launching  JavaRuntime, JavaSelector, LaunchRequest, LaunchCommandBuilder
Lodestone.Crash      CrashCause{Unknown,JavaVersion,JavaMissing,OutOfMemory,ModConflict,
                   ModMissingDependency,WrongModLoader,MissingLibrary,GraphicsDriver,
                   OpenGlNotSupported,AccessViolation,DuplicateMod,CorruptJar,ForgeFailed,ConfigBroken}
                   Confidence{Guess,Likely,Certain}
                   CrashEvidence, CrashRule, CrashReport, CrashAnalyzer
```

Typical use:

```vb
Dim dl As New Downloader(DownloadSourceRegistry.CreateDefault(), speedLimitBytesPerSecond:=0)
Dim item As New DownloadItem(url, targetPath) With {.ExpectedSha1 = sha1, .SizeHint = size, .SourceChainKey = "libraries"}
Dim result = dl.Download(item, token, Sub(pct, msg) Console.WriteLine(pct & "% " & msg))

Dim report = New CrashAnalyzer().AnalyzeFile(logPath, exitCode)
Console.WriteLine(report.Summary())

Dim cmd = New LaunchCommandBuilder().Build(req, mainClass, classPath)
```

When extending accounts, implement `IAccountProvider`. Do not change the interface shape; existing providers and tests depend on it.

---

## 6. Design decisions that look wrong but are deliberate

Do not "correct" these without asking the user.

- **`OptionStrict` is `Off`.** Chosen so implicitly-typed code compiles without mass annotations, matching how this codebase was written.
- **`ChrW` is unavailable** because `System.Windows.Forms` exposes a same-named member that shadows it. Use `Convert.ToChar(34)` for quote characters.
- **Chinese curly quotes are banned in source.** Use `「」` instead; the VB parser mishandles them.
- **Files are UTF-8 without BOM.**
- **Java runtimes register unconditionally**, including paths that do not exist. Availability is a selection-time preference, not a registration filter. This was a deliberate fix: filtering at registration caused a null-reference crash (see section 7).
- **`MyType` is `Empty`**, so `Microsoft.VisualBasic` globals are not imported. This is a project setting, not an accident. Consequences in section 7.

---

## 7. Pitfalls that already cost time

**Namespaces unavailable under `MyType=Empty`.** `Encoding`, `vbCrLf`, `vbLf`, `vbCr`, `ControlChars`, and `Chr` all fail with `BC30451`. Use `System.Text.Encoding`, `Convert.ToChar(10)`, and `Convert.ToChar(13)`. If you genuinely need the VB globals, add `<Import Include="Microsoft.VisualBasic" />` — but the current code does not, so stay consistent.

**`Error` is a VB keyword.** It cannot be a property name (`BC30183`). `DownloadResult.Error` was renamed to `ErrorMessage`.

**Parameter names shadow type names.** `AddRoot(path As String)` broke `System.IO.Path.GetFullPath` with `BC30456`. Rename the parameter (`rootDir`) and qualify fully as `System.IO.Path`.

**`List(Of String).Contains(x, comparer)` is not a thing** (`BC30057`). Use `.Exists(Function(x) String.Equals(x, target, StringComparison.OrdinalIgnoreCase))`.

**`ReadOnly` properties cannot be assigned in `RunCore`** (`BC30526`). Task result properties must be writable.

**PowerShell specifics.** No `&&`; use `;`. The console mangles Chinese output, so write to a file with `Out-File -Encoding utf8` and read it back with Python at UTF-8. Inline Python with nested quotes breaks easily; write a `.py` file via here-string and execute it. Set `$env:PYTHONIOENCODING="utf-8"` before any Python that prints Chinese.

**Real bugs already fixed — do not reintroduce.** (a) `JavaSelector.Register` used to silently drop runtimes whose path did not exist, leaving the selector returning `Nothing` and the caller crashing with `exit=-1073741819`. (b) A download against an unknown source chain with a relative URL returned a failure whose reason string was empty; it now names the problem explicitly.

**Binary string search is not evidence of a feature.** To confirm whether something is implemented, decompile or read the source. Grep for `HttpClient`, `WebClient`, `version.json`, `manifest` returns nothing here — that absence is meaningful, the presence of a UI label would not be.

---

## 8. Order of work

Follow this order; each step unblocks the next.

1. **Version JSON.** New `src\Versioning\` module: fetch `version_manifest_v2.json`, parse a single version's `version.json` (`mainClass`, `libraries`, `assetIndex`, `assets`, `arguments`), evaluate `rules` against `os.name`/`os.arch`/`features`, assemble the classpath, and convert `libraries` into `DownloadItem`s. **Done when:** given a version id, `mainClass` and `classPath` are non-empty and `LaunchCommandBuilder.Build` needs no external arguments.
2. **Vanilla install.** Version-isolated directory layout, asset index plus hashed object download through the `assets` chain, natives extraction via the `natives-windows` classifier, all wrapped in a `TaskSequence` with weights.
3. **Account HTTP.** Microsoft device-code flow (devicecode → poll token → Xbox Live → XSTS → Minecraft) and Authlib `/authserver/authenticate` + `/authserver/refresh`. Fit both behind the existing `IAccountProvider`.
4. **Modpacks.** zip exports, `.mrpack`, CurseForge manifest, MultiMC/Prism instances, HMCL exports, ATLauncher, Technic. Include BlockedMods handling and overrides merging.
5. **Process monitoring.** Capture stdout/stderr to a log, collect the exit code, feed both into `CrashAnalyzer`, discover `crash-reports`.
6. **GUI.** Single WPF window: instance list, launch button, settings, progress. Package as a single-file executable. Completing the build environment must not modify system-global state.

Multiplayer is excluded by the user. Do not add it.

---

## 9. Working style expected here

- Verify against source before asserting. The user has been told the honest capability list and will notice inflation.
- Report numbers you actually measured: line counts, file sizes, test counts, exit codes.
- When a test fails, treat it as a real defect first. The two bugs in section 7 were both surfaced by tests, not by reading code.
- Do not describe a framework with empty method bodies as a feature. `MicrosoftAccountProvider` having a `Login()` method means nothing; having no HTTP call inside it means everything.
- Deliver reports as PDF by default, with ASCII filenames for chat delivery.

---

## 10. Where things are

Origin machine paths, adjust for the new machine:

```
C:\Users\Administrator\mcwork\Lodestone          project root
  Lodestone.Core.vbproj
  src\{Core,Settings,Tasks,Downloads,Accounts,Instances,Versioning,
       Installer,Launching,Mods,Modpacks,Crash}
  tests\SmokeTest.vb  (398 lines, 100 assertions)
  tests\{VerifyExtra,VerifyLaunch,VerifyMods,VerifyReal}.vb
  bin\Release\Lodestone.Core.dll
```

Source total: 9,225 lines across 32 files. Test total: 2,332 lines across 10 files.

Do not trust byte sizes in this document: they move with every commit. Read
`README-FIRST.md` for the current measured test counts.
