"""
Builds docs/DroidLauncher-Command-Reference.pdf: every command-line program, command and parameter a DroidLauncher
user can use, from DroidLauncher.exe itself down to the official Android tools it drives.

    pip install reportlab
    python docs/make_command_reference.py

Parameters were checked against the tools' own --help output (Android CLI 1.1, avdmanager from cmdline-tools 24,
emulator 37.3, adb 1.0.41 / platform-tools 37.0.3).
"""
from pathlib import Path
from xml.sax.saxutils import escape

from reportlab.lib import colors
from reportlab.lib.enums import TA_CENTER
from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import ParagraphStyle, getSampleStyleSheet
from reportlab.lib.units import mm
from reportlab.platypus import (KeepTogether, PageBreak, Paragraph, Spacer, Table, TableStyle)
from reportlab.platypus.doctemplate import BaseDocTemplate, Frame, PageTemplate
from reportlab.platypus.tableofcontents import TableOfContents

OUT = Path(__file__).with_name("DroidLauncher-Command-Reference.pdf")
VERSION = "0.1.0"

ACCENT = colors.HexColor("#2E7D32")
CODE_BG = colors.HexColor("#F3F5F7")
GRID = colors.HexColor("#D0D7DE")
MUTED = colors.HexColor("#57606A")

ss = getSampleStyleSheet()
S = {
    "title": ParagraphStyle("title", parent=ss["Title"], fontSize=28, leading=34, textColor=ACCENT, spaceAfter=6),
    "subtitle": ParagraphStyle("subtitle", parent=ss["Normal"], fontSize=13, leading=18, alignment=TA_CENTER, textColor=MUTED),
    "h1": ParagraphStyle("h1", parent=ss["Heading1"], fontSize=18, leading=22, textColor=ACCENT, spaceBefore=4, spaceAfter=8),
    "h2": ParagraphStyle("h2", parent=ss["Heading2"], fontSize=12.5, leading=16, spaceBefore=10, spaceAfter=4),
    "body": ParagraphStyle("body", parent=ss["BodyText"], fontSize=9.5, leading=13.5, spaceAfter=5),
    "note": ParagraphStyle("note", parent=ss["BodyText"], fontSize=8.8, leading=12, textColor=MUTED, spaceAfter=5),
    "code": ParagraphStyle("code", fontName="Courier", fontSize=8.6, leading=11.2, backColor=CODE_BG,
                           borderPadding=(4, 5, 4, 5), spaceBefore=3, spaceAfter=7, wordWrap="CJK"),
    "cell": ParagraphStyle("cell", parent=ss["BodyText"], fontSize=8.6, leading=11.4),
    "cellcode": ParagraphStyle("cellcode", fontName="Courier", fontSize=8.2, leading=10.8, wordWrap="CJK"),
    "cellhead": ParagraphStyle("cellhead", parent=ss["BodyText"], fontName="Helvetica-Bold", fontSize=8.6, leading=11, textColor=colors.white),
    "toc1": ParagraphStyle("toc1", fontName="Helvetica-Bold", fontSize=10.5, leading=15, leftIndent=0),
    "toc2": ParagraphStyle("toc2", fontName="Helvetica", fontSize=9.2, leading=12.5, leftIndent=14, textColor=MUTED),
}


def p(text, style="body"):
    """Paragraph with light markup: `code`, **bold** and *italic*. Everything else is escaped."""
    out, code, bold, ital, i = [], False, False, False, 0
    text = escape(text)
    while i < len(text):
        if text[i] == "`":
            out.append('</font>' if code else '<font name="Courier" size="8.6">')
            code = not code
            i += 1
        elif text.startswith("**", i) and not code:
            out.append("</b>" if bold else "<b>")
            bold = not bold
            i += 2
        elif text[i] == "*" and not code:
            out.append("</i>" if ital else "<i>")
            ital = not ital
            i += 1
        else:
            out.append(text[i])
            i += 1
    return Paragraph("".join(out), S[style])


def code(*lines):
    return Paragraph("<br/>".join(escape(l).replace("  ", "&nbsp;&nbsp;") for l in lines), S["code"])


def params(rows, head=("Parameter", "What it does")):
    data = [[Paragraph(escape(head[0]), S["cellhead"]), Paragraph(escape(head[1]), S["cellhead"])]]
    for name, meaning in rows:
        data.append([Paragraph(escape(name), S["cellcode"]), p(meaning, "cell")])
    t = Table(data, colWidths=[62 * mm, None], repeatRows=1)
    t.setStyle(TableStyle([
        ("BACKGROUND", (0, 0), (-1, 0), ACCENT),
        ("ROWBACKGROUNDS", (0, 1), (-1, -1), [colors.white, colors.HexColor("#F7F9FA")]),
        ("GRID", (0, 0), (-1, -1), 0.4, GRID),
        ("VALIGN", (0, 0), (-1, -1), "TOP"),
        ("LEFTPADDING", (0, 0), (-1, -1), 5), ("RIGHTPADDING", (0, 0), (-1, -1), 5),
        ("TOPPADDING", (0, 0), (-1, -1), 3), ("BOTTOMPADDING", (0, 0), (-1, -1), 3),
    ]))
    return [t, Spacer(1, 6)]


class Doc(BaseDocTemplate):
    def __init__(self, path):
        super().__init__(str(path), pagesize=A4, leftMargin=18 * mm, rightMargin=18 * mm, topMargin=20 * mm,
                         bottomMargin=18 * mm, title="DroidLauncher Command Reference",
                         author="Stelios Kaltsidis", subject="Command-line programs, commands and parameters")
        frame = Frame(self.leftMargin, self.bottomMargin, self.width, self.height, id="f")
        self.addPageTemplates([PageTemplate("p", [frame], onPage=self._decorate)])

    def _decorate(self, canvas, doc):
        if doc.page == 1:
            return
        canvas.saveState()
        canvas.setFont("Helvetica", 8)
        canvas.setFillColor(MUTED)
        canvas.drawString(self.leftMargin, A4[1] - 12 * mm, f"DroidLauncher {VERSION} - Command Reference")
        canvas.drawRightString(A4[0] - self.rightMargin, 10 * mm, f"Page {doc.page}")
        canvas.setStrokeColor(GRID)
        canvas.line(self.leftMargin, A4[1] - 13.5 * mm, A4[0] - self.rightMargin, A4[1] - 13.5 * mm)
        canvas.restoreState()

    def afterFlowable(self, f):
        if isinstance(f, Paragraph) and f.style.name in ("h1", "h2"):
            level = 0 if f.style.name == "h1" else 1
            text = f.getPlainText()
            key = f"h{id(f)}"
            self.canv.bookmarkPage(key)
            self.canv.addOutlineEntry(text, key, level=level, closed=level > 0)
            self.notify("TOCEntry", (level, escape(text), self.page, key))  # TOC re-parses markup: keep <version>



story = []
H1 = lambda t: story.append(p(t, "h1"))
H2 = lambda t: story.append(p(t, "h2"))
B = lambda t: story.append(p(t))
N = lambda t: story.append(p(t, "note"))
C = lambda *l: story.append(code(*l))
T = lambda rows, head=("Parameter", "What it does"): story.extend(params(rows, head))

# ── Cover ──
story += [Spacer(1, 55 * mm), p("DroidLauncher", "title"), p("Command Reference", "subtitle"), Spacer(1, 6 * mm),
          p(f"Version {VERSION}  -  every command and parameter you can use with DroidLauncher and the official "
            "Android tools it runs", "subtitle"),
          Spacer(1, 70 * mm),
          p("Stelios Kaltsidis  -  MIT License  -  github.com/Stelakis/DroidLauncher", "subtitle"),
          PageBreak()]

# ── Contents ──
story.append(Paragraph("Contents", ParagraphStyle("contents", parent=S["h1"])))  # not an "h1": stays out of the TOC
toc = TableOfContents()
toc.levelStyles = [S["toc1"], S["toc2"]]
story += [toc, PageBreak()]

# ── 1. How to read ──
H1("1. How to read this guide")
B("DroidLauncher is a window app: everything in it works with buttons. Under the hood it runs Google's official "
  "command-line tools, and you can run the same commands yourself in **PowerShell** or **Command Prompt**. "
  "This guide lists every program, command and parameter involved:")
for line in ["**Chapters 2-4**: DroidLauncher itself: the app's own options, the installer, and building from source.",
             "**Chapters 5-9**: the Android SDK tools (Android CLI / sdkmanager, avdmanager, emulator, mksdcard, adb).",
             "**Chapters 10-11**: commands you type *inside* a device (adb shell) or send to the emulator (adb emu).",
             "**Chapters 12-13**: Windows commands, environment variables and files DroidLauncher uses."]:
    story.append(p("- " + line))
H2("Notation")
T([("<name>", "A value you replace, e.g. `<serial>` becomes `emulator-5554`. Don't type the angle brackets."),
   ("[option]", "Optional. Leave it out to use the default."),
   ("a|b", "Pick one of the alternatives."),
   ("<SDK>", "Your Android SDK folder, e.g. `E:\\Android\\Sdk` (shown on DroidLauncher's Setup page). The default is `%LOCALAPPDATA%\\Android\\Sdk`."),
   ("Used by DroidLauncher", "Marks the exact command the app runs for a button, so you can repeat it by hand.")],
  head=("Written as", "Meaning"))
H2("Running a tool from PowerShell")
B("The SDK tools are not on your PATH by default. Run them with their full path; in PowerShell a quoted path needs "
  "the call operator `&` in front:")
C("& \"E:\\Android\\Sdk\\platform-tools\\adb.exe\" devices", "& \"E:\\Android\\Sdk\\emulator\\emulator.exe\" -list-avds")
B("Or add the folders to PATH for the current window only (nothing is changed permanently):")
C("$env:Path += \";E:\\Android\\Sdk\\platform-tools;E:\\Android\\Sdk\\emulator;E:\\Android\\Sdk\\cmdline-tools\\latest\\bin\"")
H2("Where each tool lives")
T([("<SDK>\\cmdline-tools\\latest\\bin\\android.exe", "Android CLI (new SDK manager), chapter 5"),
   ("<SDK>\\cmdline-tools\\latest\\bin\\sdkmanager.bat", "Classic SDK manager, chapter 5"),
   ("<SDK>\\cmdline-tools\\latest\\bin\\avdmanager.bat", "Creates and deletes virtual devices (needs Java), chapter 6"),
   ("<SDK>\\emulator\\emulator.exe", "The Android Emulator, chapter 7"),
   ("<SDK>\\emulator\\mksdcard.exe", "Creates SD card images, chapter 8"),
   ("<SDK>\\platform-tools\\adb.exe", "Android Debug Bridge, chapters 9-11")], head=("Path", "Tool"))
story.append(PageBreak())

# ── 2. DroidLauncher.exe ──
H1("2. DroidLauncher.exe")
B("Normally you start DroidLauncher from the Start menu or by double-clicking it. It also accepts two options, "
  "meant for automation and for making README screenshots.")
C("DroidLauncher.exe [--page <number>] [--screenshot <file.png>]")
T([("--page <number>", "Opens this page instead of the default one. `0` Virtual devices, `1` System images, `2` Settings, `3` Setup."),
   ("--screenshot <file.png>", "Waits 15 seconds (so the startup checks finish), saves a PNG of the window's content to the file, then closes the app.")])
H2("Examples")
C("DroidLauncher.exe --page 2", "DroidLauncher.exe --page 1 --screenshot C:\\Temp\\images.png")
N("Installed for you only, the exe is in %LOCALAPPDATA%\\Programs\\DroidLauncher; installed for all users, in "
  "C:\\Program Files\\DroidLauncher. The portable DroidLauncher.exe can be anywhere.")

# ── 3. Installer ──
H1("3. The installer (DroidLauncher-Setup-<version>.exe)")
B("Double-click to install with a wizard. When DroidLauncher is already installed, the same file asks whether to "
  "**Update / reinstall** or **Uninstall**. For scripts and IT departments it also takes these switches "
  "(standard Inno Setup switches):")
C("DroidLauncher-Setup-0.1.0.exe [/SILENT | /VERYSILENT] [/CURRENTUSER | /ALLUSERS] [/DIR=\"<folder>\"] [...]")
T([("/SILENT", "Installs without asking questions; only a progress window is shown."),
   ("/VERYSILENT", "Installs with no window at all."),
   ("/SUPPRESSMSGBOXES", "Answers message boxes automatically (use together with /SILENT or /VERYSILENT)."),
   ("/CURRENTUSER", "Install for the current user only (no admin rights). Default folder: %LOCALAPPDATA%\\Programs\\DroidLauncher."),
   ("/ALLUSERS", "Install for all users (asks for admin rights). Default folder: C:\\Program Files\\DroidLauncher."),
   ("/DIR=\"<folder>\"", "Install into this folder instead of the default."),
   ("/TASKS=\"desktopicon\"", "Also create a desktop shortcut (off by default). /TASKS=\"\" creates none."),
   ("/NOICONS", "Don't create Start menu shortcuts."),
   ("/LOG=\"<file>\"", "Write a detailed setup log to this file (useful when something fails)."),
   ("/NOCANCEL", "Hides the Cancel button during installation."),
   ("/NORESTART", "Never restart Windows after installing (DroidLauncher never needs a restart anyway)."),
   ("/HELP or /?", "Shows the list of switches.")])
N("Silent runs never show the Update / Uninstall question: running the setup silently over an existing installation updates it.")
H2("Uninstalling from the command line")
B("The uninstaller is `unins000.exe` in the install folder (also reachable as *Uninstall DroidLauncher* in the Start "
  "menu, or Settings > Apps).")
C("& \"$env:LOCALAPPDATA\\Programs\\DroidLauncher\\unins000.exe\" /VERYSILENT /SUPPRESSMSGBOXES")
T([("/SILENT", "Uninstall with only a progress window."),
   ("/VERYSILENT", "Uninstall with no window."),
   ("/SUPPRESSMSGBOXES", "Answer message boxes automatically."),
   ("/LOG=\"<file>\"", "Write an uninstall log.")])
N("Interactive uninstalls ask whether to also delete DroidLauncher's settings and logs; silent uninstalls keep them. "
  "Virtual devices, the Android SDK and screenshots are never deleted.")

# ── 4. Building ──
H1("4. Building DroidLauncher from source")
B("Needs the .NET 10 SDK and Git. Run these in the repository folder.")
T([("git clone https://github.com/Stelakis/DroidLauncher.git", "Downloads the source code."),
   ("dotnet build", "Compiles everything (DroidLauncher.sln)."),
   ("dotnet run --project src/DroidLauncher.App", "Builds and starts the app. Options for the app go after `--`, e.g. `dotnet run --project src/DroidLauncher.App -- --page 1`."),
   ("dotnet test", "Runs the automated tests (tests/DroidLauncher.Core.Tests)."),
   ("dotnet build -c Release", "Optimized build instead of Debug.")], head=("Command", "What it does"))
H2("publish.ps1")
C(".\\publish.ps1 [-NoInstaller]")
B("Creates the release files in `dist\\`: the portable, self-contained `DroidLauncher.exe` and, when Inno Setup 6 "
  "and the installer script are present, `DroidLauncher-Setup-<version>.exe`. The version comes from `<Version>` "
  "in `src/DroidLauncher.App/DroidLauncher.App.csproj`.")
T([("-NoInstaller", "Build only the portable exe, skip the installer.")])
B("Internally it runs:")
C("dotnet publish src\\DroidLauncher.App\\DroidLauncher.App.csproj -c Release -r win-x64 --self-contained",
  "    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true",
  "    -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist")
T([("-c Release", "Optimized build configuration."),
   ("-r win-x64", "Target 64-bit Windows."),
   ("--self-contained", "Pack the .NET runtime inside, so users don't need .NET installed."),
   ("-p:PublishSingleFile=true", "Put everything into one .exe."),
   ("-p:IncludeNativeLibrariesForSelfExtract=true", "Also pack WPF's native DLLs (unpacked to a cache at first start)."),
   ("-p:EnableCompressionInSingleFile=true", "Compress the exe (smaller file, slightly slower first start)."),
   ("-p:DebugType=none", "No .pdb debug-symbol files."),
   ("-o dist", "Output folder.")])
B("and, for the installer, Inno Setup's compiler: `ISCC.exe /Q /DAppVersion=<version> <script.iss>` "
  "(`/Q` quiet, `/D` defines a value used by the script). Install Inno Setup with `winget install JRSoftware.InnoSetup`.")
story.append(PageBreak())

# ── 5. Android CLI / sdkmanager ──
H1("5. Installing SDK packages: Android CLI and sdkmanager")
B("Command-line Tools 24 and newer contain the **Android CLI** (`android.exe`); `sdkmanager.bat` still exists but is a "
  "deprecated wrapper. DroidLauncher uses the Android CLI when it's there, otherwise sdkmanager.")
H2("Package names")
T([("platform-tools", "adb and fastboot."),
   ("emulator", "The Android Emulator."),
   ("cmdline-tools;latest", "avdmanager, sdkmanager and the Android CLI."),
   ("system-images;android-36;google_apis;x86_64", "A system image: `system-images;<platform>;<variant>;<abi>`. Variants: `default` (AOSP, rootable), `google_apis` (Google APIs, rootable), `google_apis_playstore` (Play Store, not rootable)."),
   ("platforms;android-36", "Android SDK platform (for building apps; not needed to run emulators).")],
  head=("Package", "Contents"))
N("The Android CLI writes the same names with `/` instead of `;`, e.g. `system-images/android-36/google_apis/x86_64`. "
  "In PowerShell, quote names that contain `;`.")
H2("android (Android CLI)")
C("android [--sdk=<SDK>] [--no-metrics] [-v] <command> ...")
T([("--sdk=<path>", "Which Android SDK folder to work on."),
   ("--no-metrics", "Don't send usage statistics to Google. DroidLauncher always passes it."),
   ("-v, --verbose", "More output, for troubleshooting."),
   ("-V, --version", "Print the CLI's version and exit."),
   ("-h, --help", "Help for any command, e.g. `android sdk install --help`.")], head=("Global option", "What it does"))
C("android sdk install [--beta] [--canary] [--force] [--no-downgrade] <package>[@<version>] ...")
B("Installs packages. **Used by DroidLauncher** (Setup page and System images > Install): "
  "`android --no-metrics --sdk=<SDK> sdk install --no-downgrade <packages>`.")
T([("<package>[@<version>]", "One or more packages; optionally a specific version."),
   ("--no-downgrade", "Skip packages that would be replaced by an older version."),
   ("--force", "Allow downgrading to an older version."),
   ("--beta / --canary", "Also consider beta / canary (preview) packages.")])
C("android sdk list [--all] [--all-versions] [--beta] [--canary] [<pattern>]")
B("Lists installed packages, or with `--all` everything available. **Used by DroidLauncher** to fill the System images page: "
  "`android --no-metrics --sdk=<SDK> sdk list --all`.")
T([("--all", "Show all packages available in the repository, not only installed ones."),
   ("--all-versions", "Show every version of each package."),
   ("<pattern>", "Only packages whose name matches, e.g. `system-images`.")])
C("android sdk remove <package>")
B("Uninstalls a package. **Used by DroidLauncher** (System images > Uninstall).")
C("android sdk update [--beta] [--canary] [--force] [--no-downgrade] [<package>]")
B("Updates one package, or all of them when no package is given.")
T([("--ignore-outdated-xmls", "(any sdk command) Don't update other packages' XML files while installing/updating."),
   ("--platform=<os>_<arch>", "(any sdk command) Target platform, e.g. `windows_x86_64`; defaults to this PC.")],
  head=("sdk option", "What it does"))
N("The Android CLI also has `android emulator create|list|remove|start|stop` and other commands (`android --help`). "
  "DroidLauncher doesn't use them; it drives avdmanager and emulator.exe directly (chapters 6 and 7).")
H2("sdkmanager (classic)")
C("sdkmanager [--sdk_root=<SDK>] [--list | --install | --uninstall | --update | --licenses] [<packages>]")
T([("--sdk_root=<path>", "Which SDK folder to use. DroidLauncher always passes it."),
   ("--list", "List installed and available packages. Used by DroidLauncher when there is no Android CLI."),
   ("--install <packages>", "Install packages (same names as above, with `;`). Used by DroidLauncher."),
   ("--uninstall <packages>", "Remove packages. Used by DroidLauncher."),
   ("--update", "Update all installed packages."),
   ("--licenses", "Show SDK licenses that aren't accepted yet and ask y/N for each. DroidLauncher shows them in a window instead and answers for you after you click Accept."),
   ("--channel=<0-3>", "Release channel: 0 stable, 1 beta, 2 dev, 3 canary."),
   ("--include_obsolete", "Also list obsolete packages."),
   ("--verbose", "More output."),
   ("--version", "Print sdkmanager's version.")])
story.append(PageBreak())

# ── 6. avdmanager ──
H1("6. avdmanager: creating and deleting virtual devices")
B("avdmanager is a Java program: it needs a JDK 17 or newer, found through `JAVA_HOME` (DroidLauncher sets it "
  "for the tools it runs). An AVD (Android Virtual Device) is a folder `<name>.avd` plus a pointer file `<name>.ini` "
  "in `%USERPROFILE%\\.android\\avd`.")
C("avdmanager [-s | -v] [--clear-cache] <action> [action options]")
T([("-s, --silent", "Show errors only."),
   ("-v, --verbose", "Show errors, warnings and all messages."),
   ("--clear-cache", "Clear the SDK Manager repository manifest cache."),
   ("-h, --help", "Help, also per action: `avdmanager create avd --help`.")], head=("Global option", "What it does"))
H2("list")
T([("avdmanager list", "Lists targets and virtual devices."),
   ("avdmanager list avd", "Lists existing AVDs."),
   ("avdmanager list target", "Lists installed Android platforms."),
   ("avdmanager list device", "Lists device profiles (phones, tablets, ...). **Used by DroidLauncher** for the New device form.")],
  head=("Command", "What it does"))
H2("create avd")
C("avdmanager create avd -n <name> -k \"<system-image package>\" [-d <device>] [-c <size|file>] [...]")
T([("-n, --name <name>", "Name (ID) of the new AVD: letters, digits, `.`, `_`, `-`. Required."),
   ("-k, --package <package>", "System image, e.g. `\"system-images;android-36;google_apis;x86_64\"`. Required."),
   ("-d, --device <id|index>", "Device profile, e.g. `pixel_7` (see `list device`)."),
   ("-c, --sdcard <size|file>", "Size of a new SD card image (e.g. `512M`) or path to an existing one."),
   ("-g, --tag <tag>", "System image tag (e.g. `google_apis`); default: auto-selected."),
   ("-b, --abi <abi>", "CPU ABI (e.g. `x86_64`); default: auto-selected."),
   ("-p, --path <folder>", "Where to create the AVD folder instead of the default."),
   ("--skin <name>", "Optional skin (device frame)."),
   ("-f, --force", "Overwrite an existing AVD with the same name.")])
B("avdmanager then asks *Do you wish to create a custom hardware profile? [no]*. **Used by DroidLauncher**: it sends "
  "`no`, then writes your RAM/CPU/storage/GPU/keyboard choices into the AVD's `config.ini`:")
C("\"no\" | avdmanager create avd -n Pixel_7_API_36 -k \"system-images;android-36;google_apis;x86_64\" -d pixel_7 --sdcard 512M")
H2("move avd and delete avd")
T([("avdmanager move avd -n <name> -r <newname>", "Renames an AVD (folder and ID). Note: saved snapshots stop working, because they contain the old folder path. DroidLauncher's Rename only changes the display name for that reason."),
   ("avdmanager move avd -n <name> -p <folder>", "Moves the AVD folder elsewhere."),
   ("avdmanager delete avd -n <name>", "Deletes the AVD folder and pointer file. **Used by DroidLauncher** (Delete...).")],
  head=("Command", "What it does"))
story.append(PageBreak())

# ── 7. emulator ──
H1("7. emulator.exe: starting a virtual device")
C("emulator -avd <name> [options] [-qemu <args>]")
B("**Used by DroidLauncher** for Launch, Cold boot and Wipe data:")
C("emulator -avd <name> -port <port> -no-metrics                    (Launch: quick boot)",
  "emulator -avd <name> -port <port> -no-metrics -no-snapshot-load  (Cold boot)",
  "emulator -avd <name> -port <port> -no-metrics -wipe-data         (Wipe data)")
H2("Options DroidLauncher uses")
T([("-avd <name>", "Which virtual device to start (its ID, not the display name). `@<name>` is a shorthand."),
   ("-port <port>", "Console port: an even number 5554-5584. The adb port is port+1, and the device's adb serial becomes `emulator-<port>`. DroidLauncher picks a free pair so several emulators can run at once."),
   ("-no-metrics", "Don't send usage statistics to Google."),
   ("-no-snapshot-load", "Cold boot: ignore the saved quick-boot state and start Android from scratch (the state is still saved on exit)."),
   ("-wipe-data", "Factory reset: reset the user data partition to the system image's initial state."),
   ("-accel-check", "Checks whether hardware acceleration (WHPX/AEHD) works, then exits. Used by the Setup page. Not listed in `-help`, but supported.")])
H2("Other useful options")
T([("-list-avds", "List the AVD names and exit."),
   ("-version", "Print the emulator version."),
   ("-help", "All options; `-help-<option>` explains one, e.g. `-help-gpu`."),
   ("-no-snapshot-save", "Don't save the quick-boot state on exit (changes since the start are discarded)."),
   ("-no-snapshot", "Full boot and no automatic save."),
   ("-snapshot <name>", "Start from (and save to) this snapshot instead of `default_boot`."),
   ("-snapshot-list", "Show the available snapshots."),
   ("-check-snapshot-loadable <name>", "Check whether a snapshot can be loaded."),
   ("-read-only", "Allow running several instances of the same AVD (none can save snapshots)."),
   ("-no-window", "Run without a window (headless); control it with adb."),
   ("-no-audio", "Disable sound."),
   ("-no-boot-anim", "Skip the boot animation (slightly faster boot)."),
   ("-memory <MB>", "Guest RAM for this run (overrides hw.ramSize in config.ini)."),
   ("-cores <n>", "Number of virtual CPU cores."),
   ("-gpu <mode>", "Graphics: `auto`, `host` (your GPU), `swiftshader_indirect` (software), `angle_indirect`, `guest`."),
   ("-accel <mode>", "Acceleration: `auto`, `on` or `off`."),
   ("-partition-size <MB>", "Size of the system/data partitions."),
   ("-sdcard <file>", "Use this SD card image."),
   ("-no-cache", "Disable the cache partition."),
   ("-camera-back <mode> / -camera-front <mode>", "Camera emulation: `emulated`, `webcam0`, `none`, ..."),
   ("-netspeed <speed>", "Network speed, e.g. `full`, `lte`, `hsdpa`, `edge`."),
   ("-netdelay <delay>", "Network latency, e.g. `none`, `umts`, `gprs`."),
   ("-dns-server <servers>", "Use these DNS servers inside the device."),
   ("-http-proxy <proxy>", "Send TCP connections through an HTTP(S) proxy, e.g. `http://proxy:8080`."),
   ("-timezone <tz>", "Device time zone, e.g. `Europe/Athens`."),
   ("-skin <name>", "Device skin / frame."),
   ("-selinux <disabled|permissive>", "SELinux mode (for debugging)."),
   ("-writable-system", "Make the system image writable after `adb remount` (needs a rootable image)."),
   ("-delay-adb", "Hide the device from adb until the boot completes."),
   ("-show-kernel", "Print kernel messages to the console."),
   ("-logcat <tags>", "Print Android's log with these tags, e.g. `*:W`."),
   ("-verbose", "Detailed startup messages (same as `-debug-init`)."),
   ("-feature <name|-name>", "Force-enable or disable (`-name`) an emulator feature."),
   ("-qemu <args>", "Pass the remaining arguments to the QEMU engine (advanced).")])
N("RAM, CPU cores, screen, storage, GPU and keyboard are normally set in the AVD's config.ini (DroidLauncher's "
  "Settings form) rather than on the command line.")

# ── 8. mksdcard ──
H1("8. mksdcard.exe: SD card images")
C("mksdcard [-l <label>] <size> <file>")
B("Creates an empty FAT32 SD card image. **Used by DroidLauncher** when you change the SD card size in a device's "
  "settings: `mksdcard -l sdcard <size>M <AVD folder>\\sdcard.img`.")
T([("-l <label>", "Volume label of the card."),
   ("<size>", "Size with unit: `K`, `M` or `G`, e.g. `512M`."),
   ("<file>", "Image file to create.")])
story.append(PageBreak())

# ── 9. adb ──
H1("9. adb: Android Debug Bridge")
B("adb talks to running devices. The first adb command starts a background **adb server** (TCP port 5037) that "
  "tracks all devices. Each emulator appears with the serial `emulator-<console port>`.")
C("adb [-s <serial>] <command> ...")
T([("-s <serial>", "Which device, e.g. `-s emulator-5554`. Needed when more than one device runs. DroidLauncher always passes it."),
   ("-e", "Use the only running emulator."),
   ("-d", "Use the only USB-connected phone.")], head=("Global option", "What it does"))
H2("Server and devices")
T([("adb start-server", "Start the adb server if it isn't running. **Used by DroidLauncher** before following a boot."),
   ("adb kill-server", "Stop the adb server (it restarts with the next command)."),
   ("adb devices [-l]", "List devices and their state: `device` (ready), `offline`, `unauthorized`. `-l` adds details. **Used by DroidLauncher** to find running emulators."),
   ("adb get-state", "Print `device`, `offline` or `bootloader`."),
   ("adb wait-for-device", "Wait until the device is connected (also `wait-for-local-device`, etc.)."),
   ("adb version", "Print adb's version."),
   ("adb reboot [bootloader|recovery]", "Restart the device."),
   ("adb root / adb unroot", "Restart the device's adb daemon with / without root rights (only Default and Google APIs images). **Used by DroidLauncher** (Root access card)."),
   ("adb logcat", "Show the device's live log (`adb logcat --help` for filters).")], head=("Command", "What it does"))
H2("Installing and removing apps")
C("adb install [-r] [-t] [-d] [-g] [--bypass-low-target-sdk-block] <app.apk>",
  "adb install-multiple [-r] [-t] [-d] [-g] <base.apk> <split1.apk> ...",
  "adb uninstall [-k] <package.name>")
T([("install <apk>", "Copy one APK to the device and install it. **Used by DroidLauncher** for dropped .apk files."),
   ("install-multiple <apks>", "Install several APKs that form ONE app (split APK) in one go. **Used by DroidLauncher** for split APKs and .xapk files."),
   ("-r", "Replace an already installed app, keeping its data. DroidLauncher always uses it."),
   ("-d", "Allow installing an older version (downgrade). DroidLauncher retries with it after INSTALL_FAILED_VERSION_DOWNGRADE, if you agree."),
   ("-t", "Allow test-only (debug) packages. Retry for INSTALL_FAILED_TEST_ONLY."),
   ("-g", "Grant all runtime permissions at install time."),
   ("--bypass-low-target-sdk-block", "Passed on to Android's package manager: install very old apps on Android 14+. Retry for INSTALL_FAILED_DEPRECATED_SDK_VERSION."),
   ("uninstall <package>", "Remove an app. **Used by DroidLauncher** when you agree to uninstall a conflicting copy first."),
   ("-k", "(uninstall) Keep the app's data and cache.")])
H2("Copying files")
T([("adb push <local> <remote>", "Copy a file to the device. **Used by DroidLauncher** to copy .xapk game data to `/sdcard/Android/obb/<package>/`."),
   ("adb pull <remote> <local>", "Copy a file from the device. **Used by DroidLauncher** to fetch screenshots and recordings."),
   ("--sync", "(push) Only copy files that are newer than on the device."),
   ("-a", "(pull) Keep the file's timestamp and mode."),
   ("-z <algorithm> / -Z", "Compress the transfer with an algorithm (`brotli`, `lz4`, `zstd`) / don't compress.")])
H2("Shell and emulator console")
T([("adb shell", "Open an interactive Linux command line inside Android (prompt `$`, or `#` as root). **Used by DroidLauncher** for Open shell (in a new console window titled *adb shell - <device>*). Type `exit` to leave."),
   ("adb shell <command>", "Run one command inside Android and return; chapter 10 lists useful ones."),
   ("adb emu <console command>", "Send a command to the emulator's console port; chapter 11.")],
  head=("Command", "What it does"))
story.append(PageBreak())

# ── 10. adb shell commands ──
H1("10. Commands inside the device (adb shell)")
B("Type these after `adb shell` (interactive) or run them directly as `adb -s <serial> shell <command>`.")
H2("Used by DroidLauncher")
T([("getprop sys.boot_completed", "`1` when Android has finished booting. Polled every 2 s while a device starts."),
   ("getprop ro.build.type", "`user` (Google Play images: no root) or `userdebug` (root possible)."),
   ("getprop ro.product.cpu.abilist", "CPU types the device runs, e.g. `x86_64,arm64-v8a` (ARM translation present)."),
   ("id -u", "`0` = running as root, `2000` = normal shell user. Shows the Root state."),
   ("screencap -p <file.png>", "Save a screenshot on the device (`-p` = PNG). DroidLauncher uses `/sdcard/droidlauncher_screenshot.png`, then pulls and deletes it."),
   ("screenrecord --time-limit <s> <file.mp4>", "Record the screen to MP4 until stopped (max 180 s)."),
   ("pkill -INT screenrecord", "Stop a recording cleanly (like Ctrl+C), so the MP4 file is complete."),
   ("rm -f <file>", "Delete a file (temporary screenshots and videos).")], head=("Command", "What it does"))
H2("screenrecord options")
T([("--time-limit <seconds>", "Stop after this time (default and maximum 180)."),
   ("--size <width>x<height>", "Video size, e.g. `1280x720` (default: screen size)."),
   ("--bit-rate <bits/s>", "Video quality, e.g. `8000000` for 8 Mbit/s."),
   ("--verbose", "Print details while recording."),
   ("--help", "All options.")])
H2("Other useful commands")
T([("getprop", "All system properties; `getprop ro.build.version.release` = Android version."),
   ("pm list packages [-3]", "Installed apps (`-3`: only ones you installed)."),
   ("pm path <package>", "Where an app's APK files are."),
   ("pm clear <package>", "Delete an app's data (like Settings > Storage > Clear)."),
   ("am start -n <package>/<activity>", "Start an app's screen; `monkey -p <package> 1` starts its launcher screen."),
   ("am force-stop <package>", "Close an app."),
   ("input keyevent <KEYCODE>", "Press a key: `KEYCODE_HOME`, `KEYCODE_BACK`, `KEYCODE_POWER`, `KEYCODE_APP_SWITCH`."),
   ("input text \"<text>\"", "Type text into the focused field (`%s` = space)."),
   ("input tap <x> <y> / input swipe <x1> <y1> <x2> <y2>", "Touch or swipe at screen coordinates."),
   ("cmd uimode night yes|no", "Android dark mode on/off."),
   ("settings get|put <system|secure|global> <key> [<value>]", "Read or change a setting, e.g. `settings put system screen_off_timeout 600000`."),
   ("wm size [<w>x<h>|reset] / wm density [<dpi>|reset]", "Show or change the screen size / density."),
   ("dumpsys battery", "Battery state (also `dumpsys activity`, `dumpsys meminfo <package>`)."),
   ("logcat -d", "Print the log collected so far and exit."),
   ("ls, cd, cat, cp, mv, mkdir, df -h, ps -A, top", "Standard Linux file and process commands."),
   ("su / exit", "There is no `su` for apps; use `adb root` instead (chapter 9). `exit` leaves the shell.")],
  head=("Command", "What it does"))

# ── 11. emulator console ──
H1("11. Emulator console commands (adb emu)")
C("adb -s emulator-5554 emu <command>")
B("The console answers `OK` on success or `KO: <reason>` on failure (adb's exit code is 0 either way).")
H2("Used by DroidLauncher")
T([("avd name", "The AVD name of this emulator. Used to match running emulators to devices in the list."),
   ("kill", "Shut the emulator down cleanly; it saves the quick-boot state first. Used by Stop."),
   ("avd snapshot save <name>", "Save a snapshot of the running device (~15 s). Used by Save snapshot."),
   ("avd snapshot load <name>", "Jump back to a snapshot (a few seconds). Used by Load."),
   ("avd snapshot delete <name>", "Delete a snapshot. Used by Delete... while the device runs."),
   ("avd snapshot list", "List the snapshots.")], head=("Command", "What it does"))
H2("Other console commands")
T([("help [<command>]", "List all console commands, or explain one."),
   ("avd status | stop | start", "Show whether the VM runs; pause / resume it."),
   ("geo fix <longitude> <latitude>", "Set the GPS position, e.g. `geo fix 23.7275 37.9838` (Athens)."),
   ("sms send <number> <text>", "Simulate an incoming SMS."),
   ("gsm call <number> / gsm cancel <number>", "Simulate an incoming phone call / hang it up."),
   ("power capacity <0-100>", "Set the battery level."),
   ("power ac on|off", "Plug / unplug the charger."),
   ("network speed <speed> / network delay <delay>", "Change network speed / latency while running (values as for -netspeed / -netdelay)."),
   ("rotate", "Rotate the screen 90 degrees."),
   ("screenrecord start <file> / screenrecord stop", "The emulator's own recorder (writes on the PC; DroidLauncher uses Android's screenrecord instead).")],
  head=("Command", "What it does"))
story.append(PageBreak())

# ── 12. Windows commands ──
H1("12. Windows commands DroidLauncher runs")
T([("winget install --id Microsoft.OpenJDK.21 --exact --source winget --accept-package-agreements --accept-source-agreements --disable-interactivity",
    "Installs Java 21 (needed by avdmanager/sdkmanager), only after you click *Install Java* on the Setup page."),
   ("sc query aehd", "Checks whether the AMD/Intel AEHD acceleration driver service is installed and running (Setup page)."),
   ("cmd /d /s /c \"title adb shell - <device> & adb -s <serial> shell || pause\"", "Opens the shell window of *Open shell*; it stays open only if adb fails, so you can read the error."),
   ("explorer /select,\"<file>\"", "*Show in folder*: opens Explorer with the screenshot/video selected.")],
  head=("Command", "Why"))
H2("Reading the emulator window theme")
B("With *Settings > Emulator windows* set to Light/Dark/Follow Windows, DroidLauncher writes one registry value "
  "before each launch (0 = light, 1 = dark). To look at it yourself:")
C("reg query \"HKCU\\Software\\Android Open Source Project\\Emulator\\set\" /v theme")

# ── 13. Environment and files ──
H1("13. Environment variables and files")
T([("ANDROID_HOME, ANDROID_SDK_ROOT", "Where to look for the Android SDK if you haven't picked a folder on the Setup page."),
   ("JAVA_HOME", "Which Java (JDK 17+) avdmanager and sdkmanager use. DroidLauncher sets it for the tools it starts."),
   ("ANDROID_AVD_HOME", "Folder with the AVDs (default `%USERPROFILE%\\.android\\avd`)."),
   ("ANDROID_USER_HOME", "Android's user folder (default `%USERPROFILE%\\.android`); AVDs are in its `avd` subfolder."),
   ("ANDROID_SERIAL", "Default device for adb when `-s` is not given.")], head=("Variable", "Meaning"))
H2("Files")
T([("%APPDATA%\\DroidLauncher\\settings.json", "DroidLauncher's settings: SDK/JDK paths, theme, emulator window theme, capture folder."),
   ("%LOCALAPPDATA%\\DroidLauncher\\logs\\<date>.log", "Full log with every command run and its output."),
   ("%USERPROFILE%\\Pictures\\DroidLauncher", "Screenshots and recordings (default; changeable on the Settings page)."),
   ("%USERPROFILE%\\.android\\avd\\<name>.avd\\config.ini", "A device's hardware settings (edited by the Settings form; backups as config.ini.bak-<date>)."),
   ("<name>.avd\\snapshots\\<snapshot>\\", "A saved snapshot; `default_boot` is the quick-boot state."),
   ("<name>.avd\\hardware-qemu.ini", "The settings the emulator really used last time (e.g. the effective RAM).")], head=("Path", "Contents"))
N("Tip: DroidLauncher's log panel shows every command it runs with its output, so you can copy a command from there "
  "and run it yourself.")

doc = Doc(OUT)
doc.multiBuild(story)
print(f"Wrote {OUT} ({OUT.stat().st_size // 1024} KB)")
