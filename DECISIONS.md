# DECISIONS

Phase 0 completed 2026-12-30. "Verified" means observed on this PC.

## Detected engine (verified)
- Unity 2022.3.28f1, IL2CPP, Windows x64, metadata version 29 (standard, readable header).
- One executable holds both games. Suikoden I = `GSD1.dll`, Suikoden II = `GSD2.dll`, shared UI and launcher = `GSDShare.dll` and `ShareUI.dll`.
- Text is drawn with TextMeshPro. Audio is CRIWARE.

## Stack

### Mod loader: BepInEx 6, IL2CPP x64, build 6.0.0-be.794
- Verified: first launch generated 108 interop assemblies in about 30 seconds and reached "Chainloader startup complete" with no warnings or errors.
- BepInEx 5 is ruled out: it does not support IL2CPP.
- MelonLoader 0.7.5 also supports IL2CPP and is the fallback, but was not tested. The known mods for this game (Suikoden-Fix, the PKCore family, Suikoden-Access) target BepInEx 6, so choosing it keeps us compatible with them.
- Native injection is ruled out: far slower to build and debug, with no benefit here.
- Trade-off: this is a "bleeding edge" build. Stay pinned to be.794 unless there is a reason to move.
- The BepInEx console window is disabled in `BepInEx.cfg` so it cannot take focus from the game. Read `BepInEx/LogOutput.log` instead.

### Hooking: hybrid
1. HarmonyX postfixes on named UI methods, to learn what changed.
2. A per-frame `Tick()` on our own persistent MonoBehaviour, to settle, deduplicate and speak.
3. Direct reads of live game objects on key press, for navigation and status.

Avoid native detours, and avoid broad UI hierarchy polling except in diagnostic dumpers.

### Speech: Prism v0.18.4, x64 `prism.dll`
- Verified: SHA-256 matches GitHub's published digest. The DLL loads, `prism_init(NULL)` succeeds, and it selects the NVDA backend. Verified in the game on 2026-12-31: NVDA backend, lines accepted.
- v1.0.0-rc1 exists, but is a pre-release. Stay on the stable version.
- Bind with our own small P/Invoke `SpeechManager` (cdecl, UTF-8). The API surface needed is about ten functions.
- Refractor (MIT) is a ready-made .NET binding, but it is built around newer .NET and linking Prism into the executable. Use as a reference only.

### Build
- C#, `net6.0` target, built with the installed .NET 8 SDK.
- `nuget.config` in the workspace adds nuget.org and the BepInEx feed. This PC has no global NuGet sources; the global config was left alone.
- The build should copy the plugin and `prism.dll` into `BepInEx/plugins/SuikodenAccessibility/`.
- Loop: build, launch, read the log. Interop is cached after the first launch.

## Prior work: Suikoden-Access (decided 2026-12-31)
- https://github.com/Artemis626/Suikoden-Access by Artemis626, MIT. Free to reuse; credit them in any release.
- **Decision:** use its whole codebase as our base, in `src/`, replacing its speech layer with Prism. This replaces the earlier idea of porting piece by piece: speech went through one class, so the swap was small.
- Below the UI, the games run ported PS1 code and logic inside the Unity shell. This is the main source of difficulty.
- Our plugin has its own GUID, so it is a separate mod. Do not install it alongside the original; both would speak.

## Descriptions (decided 2027-01-01, moments added 2027-01-03)
- Written in our own words from what the picture shows, in text files that are built into the DLL. Nothing is copied from the game, and nothing is told that the picture does not show yet.
- Moments inside a scene are tied to the step of the game's own event script, not to a clock, because the player decides how fast the conversation goes.
- Each is told once per playthrough, one or two sentences at most, because the conversation waits behind it.

## Rules
- Never commit or distribute game files, interop assemblies, decompiled code, game text or logs.
- Ship the Prism licences (MPL-2.0 plus its dependencies) with any release.
