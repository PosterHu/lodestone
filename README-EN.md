# Lodestone

A Minecraft launcher for Windows, written in VB.NET on .NET Framework 4.8.

> **Current version: 0.9.3-beta.4 (beta)** — usable, but bugs are expected.
> Download: [Releases](https://github.com/PosterHu/lodestone/releases/latest)

Lodestone resolves version manifests, installs vanilla and modded versions,
manages mods and modpacks, launches the game, and analyses crashes when it
fails. It ships as a single `Lodestone.exe` — the core library rides inside
the executable as an embedded resource.

## What it does

**Installing**

- Vanilla versions from the official manifest, with mirror fallback
  (Mojang → BMCLAPI and friends), resumable downloads and SHA-1 verification.
- Forge and NeoForge by downloading the real installer jar and running it.
- Fabric and Quilt by fetching the loader profile and writing the version JSON.
- OptiFine, both paths: modern versions run the real installer headless,
  legacy versions get a hand-written TweakClass overlay.
- LiteLoader as a JSON overlay.
- Java runtimes on demand from Adoptium (Temurin), verified by SHA-256 and
  unpacked under `<gameRoot>\runtime`, with Chinese mirrors for the archives.

**Mods and modpacks**

- Modrinth search, version listing filtered by loader and game version, and
  installation with the dependency chain resolved.
- Modpack import from Modrinth `.mrpack`, CurseForge and MultiMC/Prism formats.
- Modpack export to `.mrpack`: mods Modrinth can identify are stored as CDN
  links plus SHA-1 (a 12-mod pack comes out at a few hundred kilobytes), and
  anything unrecognised is bundled into `overrides/` so it still installs.
  `config`, `resourcepacks`, `shaderpacks` and friends travel along;
  saves are opt-in. The result reads back through this launcher's own importer.
- Local mod management: list, enable/disable, delete, update check.

**Accounts**

- Microsoft sign-in (device code → Xbox Live → XSTS → profile). The code is
  copied to the clipboard automatically and the panel offers "open in browser"
  and "copy code"; the URL already carries `?otc=<code>`, so the authorise page
  needs no typing. With no client id configured the page explains that your own
  Azure application id is required and links to how to create one.
- Offline accounts with generated UUIDs, renameable right on the account page
  (the settings page's player name follows). The UUID is derived from the name,
  so the UI shows the old and new UUID and warns about UUID-keyed saves.
- Authlib-injector external login for skin stations.

Account tokens are stored with DPAPI, so they are per-Windows-user and
encrypted at rest.

**Launching and diagnosis**

- Command line builder covering both the legacy `minecraftArguments` and the
  modern rule-gated `arguments`, with natives extraction and placeholder
  resolution.
- Process monitor capturing stdout/stderr, exit code and `crash-reports/`,
  feeding a tiered crash analyser that names the likely cause.
- Visible failures: before installing or downloading the launcher verifies the
  game directory exists **and is writable**. A rejection is reported with the
  cause, the exact path, the next click, and a concrete alternative; the
  settings page marks the directory field in place and offers "use suggested
  directory" / "open parent folder". The log page offers copy and save-as.
  Global handlers cover both the dispatcher and worker threads, so any error is
  shown and written to `%APPDATA%\Lodestone\crash.log` — the window no longer
  disappears silently.
- Mod attribution: the analyser also reads each jar's `neoforge.mods.toml` /
  `fabric.mod.json` and class packages, so it names the specific mod rather
  than only the category of failure, and the crash window shows the evidence
  plus any runner-up candidates. A package root two mods share (Sodium and
  Sodium Extra both live under `net.caffeinemc.mods`) is not treated as two
  culprits.

**Game options**

Language and the accessibility aids are written into the game's options.txt` before every launch. Minecraft rewrites that file when it exits, so a launcher that set them once would see them reverted on the next run. The defaults are Simplified Chinese with the aids off; both are switchable on the settings page.

**Interface**

The UI follows PCL2's design language: a narrow left navigation rail (Launch /
Download / More / Settings) and a content area of rounded cards using the
signature teal accent (`#0FBFA8`), with a self-drawn title bar (draggable,
minimise and close; no system title bar).

- **Light theme is the default**; switch to dark under Settings → About →
  Appearance. The change applies immediately and is saved to the config.
  Every colour lives in `src/UI/Theme/Light.xaml` and `Dark.xaml`
  `ResourceDictionary` files, with shared control styles in `Styles.xaml` —
  no colours are hard-coded in the UI.
- **Launch page**: version cards with search, a large current-version card, a
  full-width launch button, loader badges, quick-entry cards, live log and the
  auto-download-Java switch.
- **Loader install (folded into the vanilla page)**: pick a Minecraft version on
  Download → Vanilla and the six loader rows (Forge / NeoForge / Fabric / Quilt /
  OptiFine / LiteLoader) appear on the same page, each with live status
  (can add / fetching / N builds / no builds / query failed). Clicking a whole
  row opens its version picker; confirming shows the version inline and it can be
  changed again. The single 开始下载 button installs vanilla first and then the
  chosen loader, or just vanilla when no loader is selected — the loader's
  Minecraft version follows the picked version automatically.
- **Download page**: a sub-nav (vanilla / mod / modpack / loader) where "loader"
  and "vanilla" are the same page. The vanilla pane is a year-grouped, searchable
  and sortable version list; picking a version locks it in and reveals the loader
  rows, and installed versions are marked green. The mod pane loads Modrinth's
  popular list **sorted by downloads** as soon as it opens, with icons, authors
  and compact counts (1.2M / 340K); typing switches to relevance ordering and
  clearing returns to the popular list. With no loader-equipped instance the list
  still loads for browsing, and only installing is gated — with a 去装加载器
  shortcut to the download page.
- **More page**: entry cards for modpack import, modpack export, mod search,
  About and manual crash-log analysis.
- **Settings page**: Launch / Directories & Identity / About secondary
  navigation, with the theme switch under About.
- The crash dialog follows the same light/dark palette while keeping all of
  its mod-attribution logic.

Alongside the four main pages, the version settings page (per-instance memory
and window overrides, mod manager, saves browser), account management, mod
search/install, modpack import/export and loader query/install are all present.

## Building

The project builds with plain MSBuild — no Visual Studio IDE and no `.sln` are
required.

Prerequisites:

| Purpose | What you need |
|---|---|
| MSBuild | Visual Studio Build Tools, or the in-box `MSBuild.exe` from .NET Framework 4.8 |
| VB compiler | Roslyn (`vbc.exe`) if you want `NameOf` and newer syntax; the in-box VB 11 compiler is too old |
| Reference assemblies | .NET Framework 4.8 targeting pack, or the NuGet package `Microsoft.NETFramework.ReferenceAssemblies.net48` unpacked anywhere |

```powershell
$env:FrameworkPathOverride = "<v4.8 reference assemblies>"
$mb = "<MSBuild.exe>"

# Core first: the launcher embeds Core.dll and cannot build without it.
& $mb Lodestone.Core.vbproj     /p:Configuration=Release /v:m /nologo
& $mb Lodestone.Launcher.vbproj /p:Configuration=Release /v:m /nologo
```

If your MSBuild resolves the old in-box VB compiler, point it at Roslyn:

```powershell
& $mb Lodestone.Core.vbproj /p:Configuration=Release `
  /p:VbcToolPath="<dir containing vbc.exe>" /p:VbcToolExe=vbc.exe
```

The output is `bin\Release\Lodestone.exe` — one file, no loose dependencies.

## Tests

Each test is a self-checking console program that prints
`=== RESULT: N passed, M failed ===` and exits non-zero on failure.

| Suite | Covers | Network |
|---|---|---|
| `SmokeTest` | core units: settings, tasks, downloads, crash rules, accounts, Java | no |
| `VerifyExtra` | modpack formats, instance scan/rename, per-instance settings, process monitor | no |
| `VerifyLaunch` | command line building for modern and legacy versions | no |
| `VerifyAccounts` | DPAPI account store round-trip | no |
| `VerifyOptions` | `options.txt` language and accessibility injection | no |
| `VerifyExport` | modpack export in both modes, plus round-trip import | no |
| `VerifyAuthlib` | authlib-injector login, profile binding, token refresh | no |
| `VerifyAttribution` | crash log to specific mod attribution | no |
| `VerifyMods` | Modrinth search, listing, install, dependency chain | yes |
| `VerifyReal` | full vanilla install and a real resolved command line | yes |
| `VerifyLoader` | Fabric install, Quilt/Forge listing | yes |
| `VerifyForge` | real Forge installer, end to end | yes |
| `VerifyNeoForge` | real NeoForge installer, end to end | yes |
| `VerifyOptiFine` | vanilla install then real OptiFine installer, end to end | yes |
| `ProbeJavaAll` | provisioning and selection for Java 8/17/21/25 | yes |

Run them from `tests\bin\Release` after building the corresponding project.
The network suites download hundreds of megabytes on a cold cache.

## Layout

```
src/Core/          service locator, JSON reader/writer
src/Settings/      flat config keys with per-instance layering
src/Tasks/         weighted progress sequences
src/Downloads/     multi-source download engine, HTTP helpers
src/Accounts/      Microsoft, offline and authlib providers, DPAPI store
src/Versioning/    version JSON, manifests, resolver, layout
src/Installer/     vanilla plus each loader
src/Launching/     Java discovery/provisioning, command line, process monitor
src/Mods/          Modrinth client, mod installer, local mod service
src/Modpacks/      modpack reader and installer
src/Crash/         tiered crash analysis
src/UI/            the WPF window and dialogs
```

## Notes

- `local-secrets/` holds an optional compile-time Microsoft application id for
  personal builds. It is git-ignored; without it the public variant builds and
  asks for an id at runtime. See `local-secrets/README.txt`.
- `local-libs/` is a drop-in directory for manually supplied jars when every
  reachable Maven mirror is missing an artifact. See `local-libs/README.txt`.
- Attribution for the projects whose behaviour informed this one is in
  `ACKNOWLEDGEMENTS.md`; it must stay with any redistribution.

## Licence

See `LICENSE`.
