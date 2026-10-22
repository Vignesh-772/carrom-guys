# Launch: what the player sees, and why it is never white

Owner items #10 (a white screen at launch on some older phones) and #11
(startup time). Nothing here has been measured on a low-end phone yet; the
timings below are estimates from desktop benchmarks scaled to an A53-class
phone. The launch log line (below) is how to get real numbers.

## What is on screen, from tap to home

| Time | Who draws it | What it shows |
| --- | --- | --- |
| Process start | Android | Android 12+: the system splash, `#231F20` (Unity writes the splash colour into `staticSplashScreenBackgroundColor`; checked in a built bundle's `resources.pb`). Older Android: the activity's window background, which Unity's own theme sets to black (`@android:color/black`), not the launch colour. Dark either way, never white. |
| Engine start | Unity's static splash view | `#231F20` with no logo (`m_SplashScreenBackgroundColor`; no `androidSplashScreen` image is set). |
| First frame | `App.Awake` | The loading view: `#231F20`, the lobby logo and a progress bar (`LoadingScreen`). |
| After that | `App.Start`, a step at a time | Still the loading view. The table, sound, match controller and home screen are built behind it. |
| Reveal | `LaunchGate` | The loading view fades out over the home screen. The home screen has already been drawn under it for two frames. |

iOS shows its launch screen first. It is set to a plain background-colour
launch screen in `#231F20`. Unity's Default storyboard has a white root view.

`#231F20` is `LoadingScreen.Colour`. `BuildScript` sets the splash to it on
every Android build, and `LaunchSettingsTests` checks the project file.

## The staged launch

`App.Awake` does only what the first frame needs:

- resolves the graphics tier, so a render-size change never comes after the first frame;
- sets the camera's clear colour to the launch colour;
- builds the interface and the loading view.

Then `App.Start` runs these steps, each timed with `StartupTimings`:

1. **lighting**: the key light and the environment cubemap.
2. **camera**: `CameraRig`.
3. **board**: `BoardView.BuildSteps`. It builds the meshes and stand-in
   colours, then takes the sprites from the painter thread, then sets up the
   effects and the player's equipped look.
4. **table_drawn**: the opening position is drawn behind the loading view for
   two frames. This makes the driver build the table's pipelines now, not in
   the first match. Nothing recorded or shipped is needed for it.
5. **sound**: `SoundBank`.
6. **match**: `MatchController`, the HUD hooks and `FramePace`.
7. **home**: the home screen, built under the loading view.

Steps run back to back until 50 ms of a frame has gone, then the loading view
gets a frame. A step that throws is logged as an error and the launch goes on.

The reveal waits until the home screen has been drawn twice under the loading
view and the arena is painted. It never waits longer than
`App.RevealTimeoutSeconds` (6 s), whatever is still missing. The loading view
can never hang.

## Off the main thread

All of this runs on the painter thread (`ArtCache`), as pure managed code:

- the arena (`Arena.PaintFor`, with a managed half-float conversion);
- every small sprite (`TableSprites`);
- the rail, beads and caps (urgent jobs, ahead of the boards);
- the boards, coins and strikers (ordinary jobs).

Stand-ins are the theme's own colours, never white. The rail is its lacquer
colour, the arena its edge colour and the pocket floor black. The caps stay
hidden until they are painted.

The maple veneer ships as uncompressed RGB24. Reading it is one copy of its
bytes, after an asynchronous load; the painter turns the bytes into pixels.
With ASTC, the engine decoded four million texels on the main thread. The
pixels are let go once the board is painted. The 2K normal and gloss maps load
asynchronously too.

The Remote Config, Play Games and app-config start-ups run after the first
frame (`AfterFirstFrame`), one per frame.

## Build settings that matter to a launch

- **LZ4HC game data** (`BuildScript.Compressed`). The default ZIP is Unity's
  slowest to load. An old Unity issue (1287839) saw LZ4 regress on some
  devices: compare "Fully drawn" before and after on one low-end phone.
- **A Vulkan device filter** (`VulkanFilters`, written to
  `Assets/Settings/VulkanDeviceFilters.asset` at every Android build). These
  phones run on GLES3, which stays listed after Vulkan:
  - Android 9 and older;
  - Mali T-series;
  - Mali-G71 and Mali-G72;
  - PowerVR GE8xxx.
- **No stack traces on release builds' ordinary log lines.** Errors and
  exceptions keep theirs.

## Measuring a launch

At the end of every launch, one log line gives the time of each phase since
the engine started:

```
adb logcat | grep -E "Fully drawn|\[carrom\] launch"
[carrom] launch: app_awake 812 ms, first_frame 1020 ms, lighting ..., ready 2410 ms
```

Android's own `Fully drawn` line comes when Unity draws its first frame. That
is now the loading view, so it measures how soon the brand is on screen; the
`ready` mark measures how soon the home screen is.

`[carrom] maple read in N ms` times the veneer read.

The marks are `StartupTimings`, the one start-up clock: App's steps above, and
telemetry's phases around them (`scripts`, `before_scene`, `after_scene`,
`home_drawn`, `board_art`). Where telemetry runs (an Android player), the same
`ready` that writes the log line sends them all as one `startup_timing` event
(docs/analytics.md), and each step is a checkpoint: a launch that hangs in a
step is reported by the next one as `startup_incomplete`, naming the last
step it finished.

## Known launch failure: IL2CPP resource extraction (environmental)

On the first launch after each install or update, IL2CPP copies
`assets/bin/Data/Managed` (the 12.5 MB `global-metadata.dat` and its
resources) to `/sdcard/Android/data/in.vickyapp.carromguys/files/il2cpp`. If
the copy fails, Unity shows a modal "Error — Not enough storage space to
install required resources." (a light dialog on a dark screen), and the game
never starts. No code of ours runs before it, so the game cannot work around
it.

- **Seen on:** the investigation's emulator. The `il2cpp` folder there
  belonged to an earlier install's user id (`u0_a238`), while the app now runs
  as `u0_a240`. Fix it with
  `adb shell rm -rf /sdcard/Android/data/in.vickyapp.carromguys/files/il2cpp`.
- **Likely on players' phones:** a nearly full 16 or 32 GB phone.
- **How to recognise it:** logcat shows `il2cpp failed to extract resources`
  after `Extracting il2cpp resources`.
- **What helps:** stripping the metadata smaller (managed stripping with a
  `link.xml`; not done yet, it needs a full device pass), and the player
  freeing storage.
