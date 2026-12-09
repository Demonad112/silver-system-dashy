using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Board.Collectors.Calls;

namespace Board.Shell;

/// <summary>
/// System-wide hotkey (B07, D136) via Win32 <c>RegisterHotKey</c> on a dedicated thread with its own message loop.
/// A press runs the callback (open the quick-log form). Registration fails when another app owns the combination;
/// that is reported, never fatal. No-op on other platforms (dev only).
/// </summary>
public sealed partial class GlobalHotkey : IDisposable
{
    private const int HotkeyId = 0xB07;
    private const uint WmHotkey = 0x0312;
    private const uint WmQuit = 0x0012;
    private const uint ModNoRepeat = 0x4000;

    private readonly Thread? _thread;
    private uint _threadId;

    private GlobalHotkey(Thread? thread) => _thread = thread;

    /// <summary>True once the OS accepted the registration.</summary>
    public bool Registered { get; private set; }

    /// <summary>Registers <paramref name="spec"/>; returns a handle to dispose on shutdown. Writes one line to <paramref name="log"/> on failure.</summary>
    public static GlobalHotkey Start(HotkeySpec? spec, Action onPressed, TextWriter log)
    {
        ArgumentNullException.ThrowIfNull(onPressed);
        ArgumentNullException.ThrowIfNull(log);
        if (spec is null || !OperatingSystem.IsWindows())
        {
            return new GlobalHotkey(null);
        }

        return StartWindows(spec, onPressed, log);
    }

    [SupportedOSPlatform("windows")]
    private static GlobalHotkey StartWindows(HotkeySpec spec, Action onPressed, TextWriter log)
    {
        using var ready = new ManualResetEventSlim();
        GlobalHotkey? self = null;
        var thread = new Thread(() =>
        {
            self!._threadId = NativeMethods.GetCurrentThreadId();
            self.Registered = NativeMethods.RegisterHotKey(IntPtr.Zero, HotkeyId, (uint)spec.Modifiers | ModNoRepeat, (uint)spec.VirtualKey);
            var error = Marshal.GetLastPInvokeError();
            ready.Set();
            if (!self.Registered)
            {
                log.WriteLine($"warning: hotkey {spec.Text} is not available (in use by another app? error {error}); set calls.yaml hotkey to another key.");
                return;
            }

            try
            {
                while (NativeMethods.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
                {
                    if (msg.Message == WmHotkey && (int)msg.WParam == HotkeyId)
                    {
                        try
                        {
                            onPressed();
                        }
                        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
                        {
                            log.WriteLine($"warning: hotkey action failed: {ex.Message}");
                        }
                    }
                }
            }
            finally
            {
                NativeMethods.UnregisterHotKey(IntPtr.Zero, HotkeyId);
            }
        })
        {
            IsBackground = true,
            Name = "board-hotkey",
        };
        self = new GlobalHotkey(thread);
        thread.Start();
        ready.Wait(TimeSpan.FromSeconds(5));
        return self;
    }

    public void Dispose()
    {
        if (_thread is null || !OperatingSystem.IsWindows() || _threadId == 0)
        {
            return;
        }

        NativeMethods.PostThreadMessageW(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    [SupportedOSPlatform("windows")]
    private static partial class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Msg
        {
            public IntPtr Hwnd;
            public uint Message;
            public IntPtr WParam;
            public IntPtr LParam;
            public uint Time;
            public int PtX;
            public int PtY;
            public uint Private;
        }

        [LibraryImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

        [LibraryImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool UnregisterHotKey(IntPtr hWnd, int id);

        [LibraryImport("user32.dll")]
        internal static partial int GetMessageW(out Msg msg, IntPtr hWnd, uint min, uint max);

        [LibraryImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool PostThreadMessageW(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);

        [LibraryImport("kernel32.dll")]
        internal static partial uint GetCurrentThreadId();
    }
}
