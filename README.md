# DroidLauncher

A Windows desktop manager and launcher for the **official Android Emulator**. It is a friendly front end for
Google's own SDK tools (`sdkmanager`, `avdmanager`, `emulator.exe`, `adb`). It does **not** contain an emulator of its own.

> Status: **Phase 4** (setup wizard, system images, virtual devices, launching, running several emulators,
> installing apps by drag & drop). Next phases add snapshots and root. See the roadmap below.

![Setup page](docs/screenshots/01-setup-fresh.png)

## Requirements

| What | Why |
|---|---|
| Windows 10/11 x64 | WPF app |
| [.NET 10 SDK](https://dotnet.microsoft.com/download) (to build) | `winget install Microsoft.DotNet.SDK.10` |
| Java 17+ (JDK) | `sdkmanager`/`avdmanager` are Java programs. The Setup page can install Microsoft OpenJDK 21 via winget. |
| CPU virtualization | AMD: **SVM Mode** enabled in BIOS/UEFI. Intel: **VT-x**. |
| A hypervisor backend | **Windows Hypervisor Platform (WHPX)** (recommended), *or* the **Android Emulator Hypervisor Driver (AEHD)**. |

### Turning on hardware acceleration (AMD)

1. **BIOS/UEFI:** reboot, enter setup (usually `Del` or `F2`), enable **SVM Mode** (often under
   *Advanced â†’ CPU Configuration*; on MSI boards under *OC â†’ Advanced CPU Configuration*).
2. **WHPX:** Start â†’ *Turn Windows features on or off* â†’ tick **Windows Hypervisor Platform** â†’ OK â†’ restart.
   Or in an **admin** PowerShell:
   ```powershell
   Enable-WindowsOptionalFeature -Online -FeatureName HypervisorPlatform -All
   ```
3. Check with `emulator -accel-check`, or the **Re-check** button on the Setup page.

DroidLauncher never changes Windows settings on its own. The "Enable Windows Hypervisor Platform" button
asks for confirmation first, and Windows then shows its own administrator prompt.

## Build & run

```powershell
git clone https://github.com/<your-user>/DroidLauncher.git
cd DroidLauncher
dotnet build
dotnet run --project src/DroidLauncher.App
dotnet test
```

### Installer and single .exe

```powershell
winget install JRSoftware.InnoSetup   # once: the installer compiler
.\publish.ps1                         # or .\publish.ps1 -NoInstaller for just the exe
```

This creates two files in `dist\`:

| File | What it is |
|---|---|
| `DroidLauncher-Setup-<version>.exe` | **The installer** (recommended for users). Lets you pick *Install for me only* (no admin rights, `%LOCALAPPDATA%\Programs\DroidLauncher`) or *for all users* (admin, `C:\Program Files\DroidLauncher`). Adds a Start menu shortcut, an optional desktop shortcut, an *Uninstall DroidLauncher* shortcut and an entry in Settings â†’ Apps. Running the same Setup file again on a PC where DroidLauncher is installed asks: *Update / reinstall*, *Uninstall* or *Cancel*. Uninstalling asks whether to also delete DroidLauncher's settings and logs. Virtual devices, the SDK and screenshots are never touched. |
| `DroidLauncher.exe` | Portable version: one self-contained file with the .NET runtime inside. Copy it anywhere and run it. |

Neither needs .NET installed. The first start takes a few seconds longer, because the exe unpacks WPF's native
libraries to a cache folder. The installer script is `installer/DroidLauncher.iss` (Inno Setup 6). The version comes
from `<Version>` in `DroidLauncher.App.csproj`. The icon is `src/DroidLauncher.App/Assets/app.ico` (16â€“256 px).

Silent install (for scripts): `DroidLauncher-Setup-<version>.exe /VERYSILENT /CURRENTUSER`.

## Setup flow (Phase 0)

1. **Java**: detected from settings, `JAVA_HOME`, common install folders (Microsoft, Adoptium, Zulu, â€¦),
   Android Studio's bundled JBR, or `PATH`.
2. **Android SDK**: detected from settings, `ANDROID_SDK_ROOT`, `ANDROID_HOME`, or `%LOCALAPPDATA%\Android\Sdk`.
   If missing, **Install / repair SDK** will:
   1. read Google's official index `https://dl.google.com/android/repository/repository2-3.xml`,
   2. download the newest stable Command-line Tools for Windows and **verify its SHA-1**,
   3. extract it to `<sdk>\cmdline-tools\latest`,
   4. ask for your consent to the SDK licenses (see below),
   5. install `platform-tools` and `emulator` with a live progress bar.

   The SDK must live in its **own folder** (for example `E:\Android\Sdk`), never a drive root like `E:\`:
   the tools scan everything inside the SDK folder and crash on protected folders such as `$RECYCLE.BIN`.
   If the SDK is at a drive root, the Setup page offers to move the SDK folders into a proper one.

   **Command-line Tools 24+ and the Android CLI:** from version 24, `sdkmanager` is deprecated and is only
   a wrapper around Google's new **Android CLI** (`cmdline-tools\latest\bin\android.exe`, `android sdk â€¦`).
   DroidLauncher detects it and calls `android.exe --no-metrics sdk install â€¦` directly (no usage statistics
   are sent). The Android CLI no longer asks y/N per license, so DroidLauncher shows the
   [Android SDK Terms](https://developer.android.com/studio/terms) once and installs only after you click
   **I agree**. With older Command-line Tools, the classic `sdkmanager --licenses` flow is used, with every
   license shown in full. `avdmanager` (still Java-based) is unchanged.
3. **Hardware acceleration**: WMI (BIOS virtualization flag, hypervisor present), AEHD service check,
   and `emulator -accel-check`, with step-by-step advice when something is missing.

## System images (Phase 1)

![System images](docs/screenshots/02-system-images.png)

- Lists every **x86_64** system image, grouped by Android version ("Android 16 (API 36)"), newest first.
  ARM images are hidden: on an x86 PC they'd run in a software emulator, far too slowly.
- By default only stable releases in the three main variants are shown:

  | Variant | Google apps | Play Store | ARM-only apps | `adb root` |
  |---|---|---|---|---|
  | Default (AOSP) | â€“ | â€“ | âœ˜ (no ARM translation) | âœ” (userdebug build) |
  | Google APIs | Play services | â€“ | âœ” (Android 11+) | âœ” (userdebug build) |
  | Google Play | Play services | âœ” | âœ” (Android 11+) | âœ˜ (production "user" build) |

  Many phone apps (Chrome, most games) contain native code only for ARM CPUs. An x86_64 emulator runs them only if
  the image includes Google's ARM-to-x86 translator. Check with `adb shell getprop ro.product.cpu.abilist`:
  `x86_64` alone means no translation, while `x86_64,arm64-v8a` means ARM apps work.

  **Show all variants & previews** also lists tablet, 16 KB page size, ATD, TV, Wear, automotive, betas and canaries.
- **Install / Uninstall** run `android sdk install|remove` (or `sdkmanager` on older tools) with a live progress bar.
  Uninstalling warns you if a virtual device still uses the image.

## Virtual devices (Phase 1)

- **New deviceâ€¦**: choose an installed Android version, a device model from `avdmanager list device`
  (phones/tablets by default; TV/Wear/Automotive optional), a name, and the hardware
  (RAM, VM heap, storage, SD card, CPU cores, GPU mode, orientation). The AVD is created with
  `avdmanager create avd -n â€¦ -k â€¦ -d â€¦`. Screen size and density come from the device model.
- **Settings editor** for each AVD: everything above plus resolution, density and device frame (skin).
  It edits the AVD's `config.ini` **safely**: unknown keys and comments are preserved, a timestamped
  `config.ini.bak-â€¦` backup is written before every save (the newest 10 are kept), and the file is replaced
  atomically. Values are validated against this PC (RAM, CPU cores), and editing a running AVD is refused.
- Changing the SD card size recreates `sdcard.img` with the emulator's `mksdcard` tool (after a warning,
  because the old card's files are lost).
- Custom skins: put skin folders into `<SDK>\skins` and pick them in the editor.
- **PC keyboard:** `avdmanager` copies `hw.keyboard=no` from phone profiles (a Pixel has no physical keyboard),
  and then the emulator ignores your keyboard. DroidLauncher sets `hw.keyboard=yes` on new devices (as Android Studio
  does). For older devices, tick *Keyboard* in the settings editor.

## Launching (Phase 2)

- **Launch** (or the â–¶ button in the list) starts the official emulator:
  `emulator.exe -avd NAME -port P -no-metrics`. All hardware settings come from the AVD's `config.ini`.
- **Quick boot vs. cold boot:** *Launch* resumes the state the emulator saved when it was last closed, which takes
  seconds. The very first start is always a full boot. *Cold boot* adds `-no-snapshot-load` and starts Android from scratch.
- **Ports:** every emulator uses an even *console* port and the next odd *adb* port (5554/5555, 5556/5557, â€¦).
  DroidLauncher picks the first free pair itself, so it knows the adb serial (`emulator-5554`) from the start.
- **Boot progress:** every 2 s it asks `adb -s emulator-P shell getprop sys.boot_completed`:
  *Starting emulatorâ€¦* (adb can't see it yet) â†’ *Booting Androidâ€¦* (connected, not ready) â†’ *Running* (`1`).
- The emulator's output streams into the log panel. If it quits before Android has booted, its last lines are
  turned into a readable message (no hardware acceleration, not enough disk space, missing system image, graphics
  failure, â€¦), and the raw output stays in the log.
- **Half-booted quick-boot states are discarded.** The emulator saves its state (`snapshots\default_boot`) every
  time it exits, even when Android hadn't finished booting, for example if it's stopped or closed during the first
  boot. Such a state can make the next quick boot hang ("Failed to load snapshot"). So if an emulator exits before
  reaching *Running*, DroidLauncher deletes the state written during that run, and the next launch is a full boot.
  An older, good state is never touched.
- **Stuck boots are pointed out:** if Android hasn't answered adb after 3 minutes, or 90 s after a failed snapshot
  load, the device shows *Not responding â€¦ Stop it, then use Cold boot*.
- Emulators keep running when you close DroidLauncher; it finds them again when you reopen it.

## Running several emulators (Phase 3)

![Virtual devices](docs/screenshots/03-virtual-devices.png)

- **Several devices at once:** each gets its own port pair (5554/5555, 5556/5557, â€¦), up to 16.
  To run the *same* device twice you'd need the emulator's `-read-only` mode; that isn't offered (yet).
- **Detection:** every 4 s the page lists emulator processes through WMI (`emulator.exe` and its engine
  `qemu-system-x86_64.exe`, matched by `-avd NAME` on their command line), with their memory use. Emulators started
  elsewhere (Android Studio, command line, an earlier DroidLauncher) show up too. Their adb serial is found with
  `adb devices` + `adb -s emulator-P emu avd name`.
- **Stop** sends `adb emu kill`: the emulator shuts down cleanly and saves its quick-boot state (a few seconds).
  If it hasn't exited after 30 s, DroidLauncher offers a **force stop** (ends the processes; unsaved state is lost).
  **Stop all** does the same for every running emulator.
- **Open shell** opens `adb -s emulator-P shell` (a Linux command line inside Android) in its own console window.
  Type `exit` to close it.
- **RAM:** the header shows how much RAM the emulators use and how much is free. Before a launch, DroidLauncher
  compares the device's real RAM + ~1 GB emulator overhead with the free RAM, and warns you if it's tight or not
  enough. You can still launch anyway.
  "Real RAM" matters: the emulator raises `hw.ramSize` to a minimum of its own per system image. On this PC,
  Android 16 Default went from 2048 to 2560 MB and Android 17 Google Play from 2048 to 4096 MB. No file states that
  minimum, but the emulator writes the values it really used to `NAME.avd\hardware-qemu.ini` at every launch.
  DroidLauncher uses that, or for a never-launched device what devices with the same image got, and the
  settings page tells you when your setting is below it.

## Installing apps (Phase 4)

Drag files onto the **Virtual devices** page, either onto a device in the list or anywhere on the page. You can
also click **Install APKâ€¦** on a running device. An overlay tells you where the files will go, or why they can't be
installed (no device running, still booting, not an app file). Dropping anywhere on the page installs on the
selected device if it runs, otherwise on the only running device.

| You drop | What happens |
|---|---|
| one `.apk` | `adb install -r app.apk` (`-r` = update if already installed, keeping its data) |
| several `.apk` parts of one app (`base.apk`, `split_config.*.apk`, â€¦) or a folder of them | `adb install-multiple -r â€¦`: all parts in one step. Of the CPU-specific parts (`config.arm64_v8a`, `config.x86_64`, â€¦) only the best one for the emulator (`ro.product.cpu.abilist`) is sent |
| several unrelated `.apk` files | DroidLauncher asks whether they're one split app or separate apps |
| `.xapk` | unpacked to a temp folder, APK(s) from its `manifest.json` installed as above, `.obb` game data copied with `adb push` to `/sdcard/Android/obb/<package>/`, temp folder deleted |

When Android refuses an app, the `INSTALL_FAILED_â€¦` code is explained in plain words. If there's a fix, you're asked first:

| Code | Offered fix |
|---|---|
| `VERSION_DOWNGRADE` (newer version installed) | reinstall with `-d` |
| `UPDATE_INCOMPATIBLE` (signed with another key) | uninstall the installed copy first (its data is lost) |
| `TEST_ONLY` (debug build) | reinstall with `-t` |
| `DEPRECATED_SDK_VERSION` (very old app on Android 14+) | `--bypass-low-target-sdk-block` |
| `NO_MATCHING_ABIS`, `OLDER_SDK`, `INSUFFICIENT_STORAGE`, `MISSING_SPLIT`, parse errors | explanation only |

**ARM-only apps** (`INSTALL_FAILED_NO_MATCHING_ABIS`): DroidLauncher reads which CPU types the app has (`lib/<abi>/` inside
the APK) and which the device runs (`ro.product.cpu.abilist`), and says which one is missing. ARM translation is only
in **Google APIs / Google Play** images (Android 11+), not in Default (AOSP) images. See the variant table above.

## Snapshots and root (Phase 5)

A **snapshot** is the complete state of the running device (memory, CPU, open apps, screen) saved to disk, so you can
jump back to that exact moment in a few seconds. The **Snapshots** card on the Virtual devices page lists them with
their thumbnail, date and size:

- **Save snapshot**: give it a name (letters, digits, `.`, `_`, `-`). It takes about 15 s and roughly as much disk space
  as the device's RAM. It runs `adb emu avd snapshot save NAME` through the emulator console.
- **Load**: the running device jumps back to the snapshot (about 3 s). Everything since is lost. A snapshot only loads
  with the same device settings, system image and emulator version it was saved with.
- **Deleteâ€¦**: works while the device runs (through the console) or is stopped (the folder is removed).
- The **quick-boot state** (`default_boot`) is the snapshot the emulator saves automatically when it closes; it's
  what *Launch* resumes from. You can delete it while the device is stopped (the next launch is then a cold boot).

Snapshots live in `NAME.avd\snapshots\<name>\` (`snapshot.pb`, `ram.bin`, `textures.bin`, `hardware.ini`,
`screenshot.png`).

**Root access** runs `adb root` / `adb unroot`: the adb daemon inside Android restarts as the root user, so
`adb shell` and the *Open shell* button get a `#` prompt. It's possible only on **Default and Google APIs** images
(`userdebug` builds). **Google Play** images are `user` builds like a real phone, and the card says so instead. This
doesn't root apps on the device (there is no `su` for apps).

## Screenshots, recordings and managing devices (Phase 6)

While a device runs, its card has two more buttons:

- **Screenshot** saves a PNG of the device's screen: `adb shell screencap -p` on the device, then `adb pull`.
- **Record screen** / **Stop recording** saves an MP4 video with Android's own `screenrecord` (at most 3 minutes,
  Android's limit; it stops by itself then). *Stop* sends `pkill -INT screenrecord`, which is like pressing Ctrl+C:
  screenrecord finishes the file properly. Just killing `adb` on the PC would leave a broken video.

Files are named `DEVICE_yyyyMMdd_HHmmss.png/.mp4` and go to `Pictures\DroidLauncher` (you can change this on the
Settings page). *Show in folder* opens Explorer with the file selected.

Managing a device:

- **Renameâ€¦** changes the name shown (`avd.ini.displayname` in config.ini), like Android Studio. The device's ID and
  folder stay the same on purpose. `avdmanager move -r` could rename those too, but snapshots store the folder's
  full path, and after such a rename none of them would load anymore.
- **Duplicateâ€¦** (device stopped) copies the folder to a new AVD with the same settings, apps and data, and writes
  its `NAME.ini` pointer file. Snapshots and the files the emulator rewrites on each launch aren't copied. The disk
  overlays (`*.qcow2`) name their base file relatively, so the copy is fully independent.
- **Wipe dataâ€¦** (device stopped) is a factory reset. It deletes the snapshots (they belong to the old data), then
  launches with `emulator -wipe-data`, which resets the user data partition to the system image's factory state.

## Settings (Phase 6)

![Settings](docs/screenshots/04-settings.png)

- **DroidLauncher**: Follow Windows / Light / Dark (WPF's Fluent theme switches immediately).
- **Emulator windows**: the emulator draws its own toolbar and Extended Controls and keeps their theme in
  `HKCU\Software\Android Open Source Project\Emulator\set\theme` (DWORD, 0 = light, 1 = dark). The default,
  *Leave as is*, never touches it. With *Follow Windows*, *Light* or *Dark*, DroidLauncher writes that value just
  before each launch, and only if it's different. It doesn't change Android's own dark mode.
- **Screenshots and recordings** folder.
- Everything is saved to `settings.json` as soon as you change it.

## Where things are stored

| Path | Contents |
|---|---|
| `%APPDATA%\DroidLauncher\settings.json` | Chosen SDK/JDK paths, app theme, emulator window theme, capture folder |
| `%USERPROFILE%\Pictures\DroidLauncher` | Screenshots and screen recordings (default) |
| `%LOCALAPPDATA%\DroidLauncher\logs\yyyy-MM-dd.log` | Full log, including stack traces |
| `%LOCALAPPDATA%\Android\Sdk` | Default SDK location |

## Architecture

```
src/DroidLauncher.Core   â† all SDK logic, no UI (testable)
  Processes/  ProcessRunner (async, live output, .bat quoting), InteractiveProcess (prompts)
  Sdk/        SdkLocator, JdkLocator, SdkEnvironment, SdkBootstrapper, SdkManagerService, LicenseService
  Accel/      AccelerationChecker
  Images/ Avd/  system images, avdmanager, config.ini editing
  Emulator/   EmulatorService (launch + boot tracking), EmulatorPorts, EmulatorErrorTranslator
  Adb/        AdbService, RootService
  Apps/       InstallPlanner (apk/split/xapk), AppInstaller, InstallErrors
  Snapshots/  SnapshotService
  Media/      CaptureService (screencap, screenrecord)
  Settings/   SettingsStore (settings.json), EmulatorWindowTheme
  Logging/ Errors/
src/DroidLauncher.App    â† WPF, MVVM (CommunityToolkit.Mvvm), DI
tests/DroidLauncher.Core.Tests â† parser + real-process tests
```

Every SDK tool is started by `ProcessRunner` and awaited asynchronously, so the UI never blocks.
Output streams live into the log panel. Errors show a one-sentence message, and the stack trace goes to the log.

## Roadmap

- [x] Phase 0: environment check & setup wizard
- [x] Phase 1: system images (install/uninstall), device profiles, AVD creation and settings editor
- [x] Phase 2: launch (quick/cold boot), boot progress via adb, friendly emulator errors
- [x] Phase 3: multiple instances, ports, stop/shell, RAM warning
- [x] Phase 4: APK drag & drop (apk, split APKs, xapk + OBB), install error explanations and retries
- [x] Phase 5: snapshots (save/load/delete, quick-boot state), adb root on Default/Google APIs images
- [x] Phase 6: screenshot/record, wipe/duplicate/rename, Settings page (app theme, emulator window theme, capture folder)

## License

DroidLauncher is released under the [MIT License](LICENSE). The Android SDK, emulator and system images it downloads
are Google's and come with their own terms, which DroidLauncher shows you before installing them.

