using System.Diagnostics;

namespace DroidLauncher.Core.Emulator;

public enum BootMode
{
    /// <summary>Resume from the state saved when the emulator was last closed (seconds). Falls back to a full boot the first time.</summary>
    Quick,
    /// <summary>Full Android boot, like turning a phone on (a minute or more).</summary>
    Cold,
    /// <summary>Factory reset: -wipe-data resets the user data partition, then a full boot.</summary>
    WipeData,
}

public enum EmulatorState
{
    /// <summary>emulator.exe started; adb can't see the device yet.</summary>
    Starting,
    /// <summary>adb sees the device, Android is still booting.</summary>
    Booting,
    /// <summary>sys.boot_completed = 1: ready to use.</summary>
    Running,
    /// <summary>The emulator was closed after it had booted.</summary>
    Stopped,
    /// <summary>The emulator quit before Android finished booting.</summary>
    Failed,
}

/// <summary>A running emulator, whoever started it. <see cref="Session"/> is set when DroidLauncher started it.</summary>
public sealed record RunningEmulator(string AvdName, string? Serial, int MemoryMb, IReadOnlyList<int> ProcessIds, EmulatorSession? Session);

/// <summary>One emulator that DroidLauncher started, and how far its boot has come.</summary>
public sealed class EmulatorSession
{
    private const int KeepLines = 60;
    private readonly Queue<string> _recent = new();

    internal EmulatorSession(string avdName, string avdDirectory, int consolePort)
    {
        AvdName = avdName;
        AvdDirectory = avdDirectory;
        ConsolePort = consolePort;
    }

    public string AvdName { get; }
    /// <summary>The AVD's folder (NAME.avd), where the quick-boot snapshot lives.</summary>
    public string AvdDirectory { get; }
    /// <summary>True once Android reported sys.boot_completed=1 in this run.</summary>
    public bool HasBooted { get; private set; }
    public int ConsolePort { get; }
    /// <summary>The name adb uses for this device, e.g. emulator-5554.</summary>
    public string Serial => $"emulator-{ConsolePort}";
    public DateTime StartedAt { get; } = DateTime.Now;

    public EmulatorState State { get; private set; } = EmulatorState.Starting;
    public string StatusText { get; private set; } = "Starting emulator…";
    /// <summary>Set when <see cref="State"/> is Failed: a friendly explanation.</summary>
    public string? ErrorMessage { get; private set; }

    public bool IsActive => State is EmulatorState.Starting or EmulatorState.Booting or EmulatorState.Running;

    internal Process? Process { get; set; }
    /// <summary>Set by Stop: an exit during boot is then expected, not an error.</summary>
    internal bool StopRequested { get; set; }

    /// <summary>Raised on a background thread whenever State or StatusText changes.</summary>
    public event Action<EmulatorSession>? Changed;

    internal void Set(EmulatorState state, string text, string? error = null)
    {
        if (State == state && StatusText == text) return;
        if (state == EmulatorState.Running) HasBooted = true;
        State = state;
        StatusText = text;
        ErrorMessage = error;
        Changed?.Invoke(this);
    }

    internal void AddOutput(string line)
    {
        lock (_recent)
        {
            _recent.Enqueue(line);
            while (_recent.Count > KeepLines) _recent.Dequeue();
        }
    }

    internal IReadOnlyList<string> RecentOutput()
    {
        lock (_recent) return _recent.ToList();
    }
}
