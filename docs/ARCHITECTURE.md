# Architecture

## Why this architecture?

### What we ruled out, and why

- **Writing an emulation core from scratch** — unnecessary. Real, community-maintained
  cores already exist for almost every system (e.g. FCEUmm for the NES, Snes9x for the
  SNES) via the libretro ecosystem.
- **Shelling out to RetroArch as an external process** — this worked, but wasn't clean:
  two separate windows, an external dependency, and a disjointed experience. It also
  ruled out true zero-config.
- **Existing C# bindings (LibRetriX)** — either abandoned (last updated 2018) or tied to
  a specific framework (Unity, UWP).

### What we chose

**[lrcpp](https://github.com/leiradel/lrcpp)** — a small, MIT-licensed, actively
maintained C++ library built specifically for writing libretro frontends. Rewind wraps
it in a thin C# layer.

## UI framework strategy

Two UI heads share one UI-agnostic core:

- **Desktop (Windows, macOS, Linux)** - **[Avalonia](https://avaloniaui.net/)**.
- **Mobile (Android, iOS)** - **[.NET MAUI](https://dotnet.microsoft.com/apps/maui)**.
- **`Rewind.Core`** - shared class library: P/Invoke wrapper, `EmulatorSession`,
  view-models, settings, library. No UI types leak into it.

Mobile caveats (for later): iOS forbids loading code dynamically, so cores must be
statically linked into the app; Android needs the engine compiled to `.so` with the NDK.

## Core concepts (for reference)

### What is a "core"?

A compiled binary (a `.dll` on Windows) that implements roughly twenty functions with a
fixed name and signature (`retro_init`, `retro_run`, `retro_load_game`, …). A core has no
idea what application is hosting it — it only knows this contract. That's exactly what
lets any core run inside any compatible frontend.

### The environment function — the heart of it all

Instead of dozens of separate functions, a core exposes a **single** function called
`environment`. Every question it has — pixel format, filesystem paths, rumble support,
etc. — goes through this one door, tagged with a number that identifies the question.
The frontend's job is to answer these questions correctly. This is where most of the
real difficulty of writing a frontend lives: there are a lot of possible questions, and
getting the answers right matters.

### How does a single frame run?

When `run()` is called (all of this happens before it returns):

1. The core asks the frontend to poll input right now (`input_poll`).
2. It starts simulating a frame.
3. Whenever it needs to know if a button is pressed, it asks (`input_state`).
4. Once a frame is ready, it hands it to the frontend (`video_refresh`).
5. It hands over audio the same way (`audio_sample` / `audio_sample_batch`).
6. `run()` returns.

The frontend is the active caller; the core is passive and responds to callbacks that
were registered ahead of time.

### The main pieces of lrcpp

| Piece | Role |
|---|---|
| `Core` (struct) | Just a table of function pointers into the core; we jump into it via `GetProcAddress` after loading `core.dll`. |
| `Frontend` (class) | The lifecycle manager: `setCore`, `loadGame`, `run`, `reset`, `serialize`/`unserialize` (save states), `cheatSet`, `getMemoryData`. |
| Components (Video, Audio, Input, Logger, Config, …) | Base classes we derive from to implement the behavior we want (drawing frames, playing audio, reading input). |
| `CoreFsm` | An internal state machine that prevents calling functions in the wrong order (e.g. `run()` before `loadGame()`). |

## Project progress

- ✅ **Initial validation** — the official lrcpp SDL2 sample was built with MSVC and
  successfully ran a real NES core (`FCEUmm`) against a legal test ROM (`nestest.nes`):
  256×240 video, audio, and input all worked correctly.
- 🔨 **In progress** — the thin C# shell (`src/engine/RewindCore.cpp`) that, instead of
  drawing directly to the screen like the SDL2 sample did, keeps the latest video/audio
  frame in memory and exposes it to C# through a handful of simple `extern "C"`
  functions.

## Console scope

| Phase | Systems | Notes |
|---|---|---|
| Phase 1 (starting point) | NES, SNES, Game Boy, Genesis, Atari 2600 | Software-rendered, no GPU required. |
| Phase 2 (later) | PS1, N64, Saturn, Dreamcast, GBA | Needs hardware rendering (OpenGL/Vulkan) from the frontend. |
| Phase 3 (later) | PS2, GameCube | 6th generation; heavy, desktop only. |
| Unresolved | Original Xbox | No libretro core exists. |
| Later decision | 7th generation (PS3, Wii, Xbox 360) | Decide after 6th generation works. |

## Folder structure

```
Rewind/
├── src/
│   ├── engine/          ← our C++ code (the bridge to libretro)
│   ├── Rewind.Core/     ← shared C# library (P/Invoke, EmulatorSession, view-models)
│   ├── Rewind.Desktop/  ← Avalonia UI
│   └── Rewind.Mobile/   ← MAUI UI (Android/iOS, later)
├── third-party/
│   ├── lrcpp/           ← external library (the core engine), vendored as a submodule
│   └── sdl2/            ← only for early prototyping (not committed, see CONTRIBUTING.md)
├── test-assets/
│   ├── cores/           ← test cores (fceumm_libretro.dll, and more later)
│   └── roms/            ← legal test ROMs
├── tools/
│   └── build.bat        ← build script for the SDL2 prototype
└── build/               ← compiled output (generated)
```

## Tools used

- **lrcpp** — the libretro integration engine (MIT).
- **SDL2** — used only for the early prototype; the final apps use Avalonia (desktop)
  and .NET MAUI (mobile) — see "UI framework strategy" above.
- **.NET / C#** — the UI and application-logic layer.

## Emulator checklist (what a frontend needs)

1. **Core layer** - `Rewind.Core` + `EmulatorSession`; expose audio and input in C#; support cores that need ROM data in memory (not just a path).
2. **Video** - pixel-format conversion (0RGB1555 / XRGB8888 / RGB565) to BGRA, aspect ratio, scaling, shaders later.
3. **Game loop** - dedicated thread, fixed timing from the core's FPS, frame pacing.
4. **Audio** - output device, ring buffer, resampling, sync to audio.
5. **Input** - keyboard + gamepad, per-port mapping, remapping UI.
6. **Environment callbacks** - system/save/core directories, variables (core options), rumble, etc.
7. **Persistence** - save states, battery saves (SRAM), rewind, cheats.
8. **Library** - ROM scanning, core auto-selection by extension, box art, recents, favorites.
9. **Core management** - bundling/downloading cores, per-platform paths.
10. **Settings** - video, audio, controls, core options.
11. **Packaging** - installers per platform; mobile (static cores on iOS, NDK on Android).

## Licensing

Rewind is meant to be sellable later, so every bundled or downloaded core needs a license that allows commercial
distribution. Several popular cores (for example Snes9x and Genesis Plus GX) use non-commercial terms and must be
replaced. Each entry in `cores.json` records its license, and the list is reviewed before any paid release.
Decisions to make early: the app's own license (GPLv3 today), whether cores run in-process or in a separate
process, and a contributor agreement if outside contributions are accepted. Get legal advice before selling.
