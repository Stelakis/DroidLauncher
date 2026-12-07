# DroidLauncher

A Windows desktop manager and launcher for the **official Android Emulator**. It is a friendly front end for
Google's own SDK tools (`sdkmanager`, `avdmanager`, `emulator.exe`, `adb`). It does **not** contain an emulator of its own.

> Status: **Phase 0** (environment check and setup wizard). Later phases add system images, AVD creation,
> launching, multi-instance, APK drag & drop, snapshots and root. See the roadmap below.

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
   *Advanced → CPU Configuration*; on MSI boards under *OC → Advanced CPU Configuration*).
2. **WHPX:** Start → *Turn Windows features on or off* → tick **Windows Hypervisor Platform** → OK → restart.
   Or in an **admin** PowerShell:
   ```powershell
   Enable-WindowsOptionalFeature -Online -FeatureName HypervisorPlatform -All
   ```
3. Check with `emulator -accel-check`, or the **Re-check** button on the Setup page.

DroidLauncher never changes Windows settings on its own. The "Enable Windows Hypervisor Platform" button
asks for confirmation first, and Windows then shows its own administrator prompt.

## Build & run

```powershell
git clone <this repo>
cd emulator
dotnet build
dotnet run --project src/DroidLauncher.App
dotnet test
```

## Setup flow (Phase 0)

1. **Java**: detected from settings, `JAVA_HOME`, common install folders (Microsoft, Adoptium, Zulu, …),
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
   a wrapper around Google's new **Android CLI** (`cmdline-tools\latest\bin\android.exe`, `android sdk …`).
   DroidLauncher detects it and calls `android.exe --no-metrics sdk install …` directly (no usage statistics
   are sent). The Android CLI no longer asks y/N per license, so DroidLauncher shows the
   [Android SDK Terms](https://developer.android.com/studio/terms) once and installs only after you click
   **I agree**. With older Command-line Tools, the classic `sdkmanager --licenses` flow is used, with every
   license shown in full. `avdmanager` (still Java-based) is unchanged.
3. **Hardware acceleration**: WMI (BIOS virtualization flag, hypervisor present), AEHD service check,
   and `emulator -accel-check`, with step-by-step advice when something is missing.

## Where things are stored

| Path | Contents |
|---|---|
| `%APPDATA%\DroidLauncher\settings.json` | Chosen SDK/JDK paths, theme |
| `%LOCALAPPDATA%\DroidLauncher\logs\yyyy-MM-dd.log` | Full log, including stack traces |
| `%LOCALAPPDATA%\Android\Sdk` | Default SDK location |

## Architecture

```
src/DroidLauncher.Core   ← all SDK logic, no UI (testable)
  Processes/  ProcessRunner (async, live output, .bat quoting), InteractiveProcess (prompts)
  Sdk/        SdkLocator, JdkLocator, SdkEnvironment, SdkBootstrapper, SdkManagerService, LicenseService
  Accel/      AccelerationChecker
  Logging/ Errors/ Settings/
src/DroidLauncher.App    ← WPF, MVVM (CommunityToolkit.Mvvm), DI
tests/DroidLauncher.Core.Tests ← parser + real-process tests
```

Every SDK tool is started by `ProcessRunner` and awaited asynchronously, so the UI never blocks.
Output streams live into the log panel. Errors show a one-sentence message, and the stack trace goes to the log.

## Roadmap

- [x] Phase 0: environment check & setup wizard
- [ ] Phase 1: system images (install/uninstall), device profiles, AVD creation and settings editor
- [ ] Phase 2: launch (quick/cold boot)
- [ ] Phase 3: multiple instances, ports, stop/shell, RAM warning
- [ ] Phase 4: APK drag & drop (apk, split APKs, xapk)
- [ ] Phase 5: snapshots, root
- [ ] Phase 6: screenshot/record, wipe/duplicate/rename, theme setting
