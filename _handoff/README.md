# Lodestone — Read This First

You are receiving a VB.NET class library, not a working launcher.

## What is in this pack

```
Lodestone/
  Lodestone.Core.vbproj                  project file
  src/                                 32 source files, 9,225 lines
    Core/            ServiceHub, AppPaths
    Settings/        SettingDef, LayeredSettings
    Tasks/           TaskEngine
    Downloads/       DownloadSource, Downloader, DownloadBatch, HttpText
    Accounts/        AccountProvider, MicrosoftAuth, OfflineAccount
    Instances/       InstanceService
    Versioning/      VersionJson, VersionManifest, VersionResolver, GameLayout
    Installer/       VanillaInstaller, LoaderInstaller, OptiFineInstaller,
                     LiteLoaderInstaller, NativesExtractor
    Launching/       LaunchCommandBuilder, JavaLocator, VersionBootstrap,
                     LaunchService, GameProcessMonitor
    Mods/            ModrinthClient, ModInstaller
    Modpacks/        ModpackReader, ModpackInstaller
    Crash/           CrashAnalyzer
  tests/                                one project per concern, each self-checking
    SmokeTest.vb                       100 assertions, no network
    VerifyExtra.vb                     modpacks, loaders, process monitor
    VerifyLaunch.vb                    launch command assembly
    VerifyMods.vb                      Modrinth search and install (live API)
    VerifyReal.vb                      real version download end-to-end
  _handoff/
    AI-BRIEF.md                        English, written for an AI agent picking this up
    AI-BRIEF.pdf                       same content, paginated
    HANDOFF-zh.md                      Chinese, fuller environment detail
    HANDOFF-zh.pdf                     same content, paginated
```

No build artifacts, no bin/obj, no temporary scripts.

## Which document to read

- **If you are an AI agent:** read `_handoff/AI-BRIEF.md`. It is written for you: verified capability list, ranked gaps, interface reference, deliberate design decisions that must not be "corrected", and seven build pitfalls already paid for.
- **If you are a human setting up a machine:** read `_handoff/HANDOFF-zh.md`. It has the full three-path build environment recipe and what to install.

## Status in one line

Resolves version JSON, installs vanilla and modded versions, launches the game and monitors the process. Modrinth search/install and modpack import work. It is still a library: there is no UI, and the launcher shell is not written.

Measured on 2026-10-24: SmokeTest 100, VerifyExtra 65, VerifyLaunch 41, VerifyMods 43 — all passing. VerifyMods and VerifyReal talk to the real services; the rest are hermetic.

## Before writing any code

Build it and run the tests. There are five test projects and each is self-checking, so run all of them:

```
SmokeTest     100 assertions, no network
VerifyExtra   65   modpacks, loaders, process monitor
VerifyLaunch  41   launch command assembly
VerifyMods    43   Modrinth search and install (live API)
VerifyReal    19   real version download end-to-end (live, ~120s)
```

Each prints `=== RESULT: n passed, 0 failed ===` and exits 0. `VerifyReal` needs a version argument and writes a few hundred MB, so run it last.

A broken baseline makes every later failure ambiguous. If the build fails on a new machine, check `_handoff/AI-BRIEF.md` section 7 first — the `MyType=Empty` namespace problem and the parameter-shadowing problem are the two that reappear when paths change.

## Scope note

Multiplayer was explicitly excluded by the project owner. Do not build it.

## Credits and independence

This codebase contains no third-party launcher source code. Architectural ideas
were informed by other launchers; see `ACKNOWLEDGEMENTS.md` for the attribution,
the measured independence evidence, and the no-affiliation statement.

Keep that file intact when redistributing. It is the form of attribution this
project owes, and removing it weakens a defensible position.
