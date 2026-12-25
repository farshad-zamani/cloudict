using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using Cloudict.Abstractions;

namespace Cloudict.Platform.Windows
{
    /// <summary>
    /// Desktop notifications on Windows, as balloon tips from a tray icon.
    ///
    /// <para>Windows will only show a balloon on behalf of a registered notification icon, so this
    /// owns one. It is the app's <em>only</em> tray icon — 2.x had a bug where a second one appeared
    /// as a stray blue "i" because notifications created their own — and it doubles as the tray
    /// presence the user sees, including the click that restores the window.</para>
    ///
    /// <para>The icon needs a window to send its callbacks to, so this creates one on a dedicated
    /// thread, the same shape as the global-hotkey listener. It is hidden but not message-only:
    /// only a real top-level window can hold the foreground for the right-click menu, without which
    /// the menu would stay open when the user clicks elsewhere, and only such windows are told when
    /// the taskbar appears.</para>
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal sealed class WindowsNotifier : INotifier, ITrayPresence
    {
        private const int WM_APP_TRAY = 0x8000 + 100;
        private const int WM_LBUTTONUP = 0x0202;
        private const int WM_LBUTTONDBLCLK = 0x0203;
        private const int WM_RBUTTONUP = 0x0205;
        private const int WM_DESTROY = 0x0002;
        private const int WM_CLOSE = 0x0010;
        private const int WM_NULL = 0x0000;
        private const int WM_TIMER = 0x0113;

        private const uint NIM_ADD = 0x00000000;
        private const uint NIM_MODIFY = 0x00000001;
        private const uint NIM_DELETE = 0x00000002;

        private const uint NIF_MESSAGE = 0x00000001;
        private const uint NIF_ICON = 0x00000002;
        private const uint NIF_TIP = 0x00000004;
        private const uint NIF_INFO = 0x00000010;

        private const uint NIIF_INFO = 0x00000001;

        private const int WS_POPUP = unchecked((int)0x80000000);
        private const int WS_EX_TOOLWINDOW = 0x00000080;

        private const uint MF_STRING = 0x0000;
        private const uint MF_SEPARATOR = 0x0800;
        private const uint TPM_RIGHTBUTTON = 0x0002;
        private const uint TPM_RIGHTALIGN = 0x0008;
        private const uint TPM_NONOTIFY = 0x0080;
        private const uint TPM_RETURNCMD = 0x0100;
        private const uint TPM_LAYOUTRTL = 0x8000;

        private readonly ManualResetEventSlim _ready = new ManualResetEventSlim(false);
        private readonly object _gate = new object();

        private Thread _pump;
        private IntPtr _hwnd;
        private IntPtr _icon;
        private WndProcDelegate _wndProc;   // kept alive: the OS holds a raw pointer
        private volatile bool _disposed;
        private bool _iconAdded;
        private string _tooltip = "Cloudict";
        private uint _taskbarCreated;
        private Func<IReadOnlyList<TrayMenuItem>> _menuItems;
        private bool _rightToLeft;

        private static void Log(string message) => DiagnosticLog.Write("WindowsNotifier", message);

        public bool IsSupported => true;

        /// <summary>Raised when the user clicks the tray icon, to bring the window back.</summary>
        public event EventHandler Activated;

        public WindowsNotifier()
        {
            _pump = new Thread(Pump) { IsBackground = true, Name = "Cloudict tray icon" };
            _pump.SetApartmentState(ApartmentState.STA);
            _pump.Start();

            if (!_ready.Wait(TimeSpan.FromSeconds(5)))
                Debug.WriteLine("[WindowsNotifier] tray window did not come up in time");
        }

        public void Show(string title, string message)
        {
            if (_disposed || _hwnd == IntPtr.Zero || !_iconAdded) return;

            try
            {
                var data = CreateData();
                data.uFlags = NIF_INFO;
                data.szInfoTitle = Truncate(title, 63);
                data.szInfo = Truncate(message, 255);
                data.dwInfoFlags = NIIF_INFO;

                Log(Shell_NotifyIcon(NIM_MODIFY, ref data)
                    ? $"notification shown: {title} - {message}"
                    : "Shell_NotifyIcon(NIM_MODIFY) failed");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WindowsNotifier] notification failed: {ex.Message}");
            }
        }

        public void SetTooltip(string text)
        {
            _tooltip = Truncate(string.IsNullOrWhiteSpace(text) ? "Cloudict" : text, 127);
            if (!_iconAdded) return;

            var data = CreateData();
            data.uFlags = NIF_TIP;
            Shell_NotifyIcon(NIM_MODIFY, ref data);
        }

        public void SetMenu(Func<IReadOnlyList<TrayMenuItem>> items, bool rightToLeft)
        {
            _rightToLeft = rightToLeft;
            _menuItems = items;
        }

        /// <summary>Balloon text is truncated by the API anyway; doing it here keeps it predictable.</summary>
        private static string Truncate(string value, int max) =>
            string.IsNullOrEmpty(value) ? string.Empty :
            value.Length <= max ? value : value.Substring(0, max);

        #region Message pump

        private void Pump()
        {
            try
            {
                _wndProc = WndProc;

                var className = "CloudictTray_" + Guid.NewGuid().ToString("N");
                var wc = new WNDCLASSEX
                {
                    cbSize = Marshal.SizeOf<WNDCLASSEX>(),
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                    hInstance = GetModuleHandle(null),
                    lpszClassName = className
                };

                if (RegisterClassEx(ref wc) == 0)
                {
                    Debug.WriteLine($"[WindowsNotifier] RegisterClassEx failed ({Marshal.GetLastWin32Error()})");
                    _ready.Set();
                    return;
                }

                // Without a title: the installer looks for Cloudict's main window by its title.
                _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
                _hwnd = CreateWindowEx(WS_EX_TOOLWINDOW, className, string.Empty, WS_POPUP, 0, 0, 0, 0,
                                       IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);

                if (_hwnd == IntPtr.Zero)
                {
                    Debug.WriteLine($"[WindowsNotifier] CreateWindowEx failed ({Marshal.GetLastWin32Error()})");
                    _ready.Set();
                    return;
                }

                LoadIcon();
                AddIcon();
                _ready.Set();

                while (!_disposed && GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WindowsNotifier] pump stopped: {ex.Message}");
                _ready.Set();
            }
        }

        /// <summary>
        /// Loads the icon from the executable's own resources, which is the same artwork the taskbar
        /// and window use.
        /// </summary>
        private void LoadIcon()
        {
            try
            {
                var exe = Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(exe))
                {
                    _icon = ExtractIcon(GetModuleHandle(null), exe, 0);
                    Log($"icon extracted from {exe}: 0x{_icon.ToInt64():X}");
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WindowsNotifier] could not load the application icon: {ex.Message}");
            }

            // Better a generic icon than none: without one the tray entry is invisible.
            if (_icon == IntPtr.Zero || _icon == new IntPtr(1))
                _icon = LoadIcon(IntPtr.Zero, (IntPtr)32512);   // IDI_APPLICATION
        }

        /// <summary>
        /// Adds the icon, trying again until it is there. Started with Windows, Cloudict can be up
        /// before the taskbar is, or while it is too busy to answer — and a Cloudict that starts in
        /// the tray without its icon could not be reached at all.
        /// </summary>
        private void AddIcon()
        {
            var data = CreateData();
            data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;

            _iconAdded = Shell_NotifyIcon(NIM_ADD, ref data);
            Log(_iconAdded
                ? $"tray icon added (hwnd 0x{_hwnd.ToInt64():X}, icon 0x{_icon.ToInt64():X})"
                : $"Shell_NotifyIcon(NIM_ADD) failed ({Marshal.GetLastWin32Error()})");

            if (_iconAdded) KillTimer(_hwnd, (IntPtr)1);
            else SetTimer(_hwnd, (IntPtr)1, 2000, IntPtr.Zero);
        }

        /// <summary>
        /// Shows the menu at the pointer and carries out what is picked. The window has to be the
        /// foreground one while the menu is open, and be sent a message after it: both are what
        /// Windows needs to close the menu on a click elsewhere (see TrackPopupMenu's remarks).
        /// </summary>
        private void ShowMenu()
        {
            var items = _menuItems?.Invoke();
            if (items == null || items.Count == 0)
            {
                Raise(Activated);
                return;
            }

            var menu = CreatePopupMenu();
            try
            {
                for (var i = 0; i < items.Count; i++)
                    AppendMenu(menu, items[i] == null ? MF_SEPARATOR : MF_STRING, (IntPtr)(i + 1), items[i]?.Text);
                SetMenuDefaultItem(menu, 1, 0);

                GetCursorPos(out var at);
                SetForegroundWindow(_hwnd);
                var chosen = TrackPopupMenuEx(menu,
                    TPM_RETURNCMD | TPM_NONOTIFY | TPM_RIGHTBUTTON | (_rightToLeft ? TPM_LAYOUTRTL | TPM_RIGHTALIGN : 0),
                    at.x, at.y, _hwnd, IntPtr.Zero);
                PostMessage(_hwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);

                if (chosen > 0) Raise((_, _) => items[chosen - 1].Invoke());
            }
            finally
            {
                DestroyMenu(menu);
            }
        }

        private NOTIFYICONDATA CreateData() => new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1,
            uCallbackMessage = WM_APP_TRAY,
            hIcon = _icon,
            szTip = _tooltip
        };

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == WM_APP_TRAY)
            {
                switch ((int)lParam)
                {
                    case WM_LBUTTONUP:
                    case WM_LBUTTONDBLCLK:
                        Raise(Activated);
                        break;

                    case WM_RBUTTONUP:
                        try { ShowMenu(); }
                        catch (Exception ex) { Debug.WriteLine($"[WindowsNotifier] menu: {ex.Message}"); }
                        break;
                }

                return IntPtr.Zero;
            }

            // The taskbar has (re)started and knows none of the icons it had.
            if (_taskbarCreated != 0 && msg == (int)_taskbarCreated)
            {
                AddIcon();
                return IntPtr.Zero;
            }

            if (msg == WM_TIMER)
            {
                if (_iconAdded) KillTimer(hwnd, (IntPtr)1);
                else AddIcon();
                return IntPtr.Zero;
            }

            // Whoever asks every window of the program to close means the main one.
            if (msg == WM_CLOSE) return IntPtr.Zero;

            if (msg == WM_DESTROY)
            {
                PostQuitMessage(0);
                return IntPtr.Zero;
            }

            return DefWindowProc(hwnd, msg, wParam, lParam);
        }

        private void Raise(EventHandler handler) =>
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { handler?.Invoke(this, EventArgs.Empty); }
                catch (Exception ex) { Debug.WriteLine($"[WindowsNotifier] handler threw: {ex.Message}"); }
            });

        #endregion

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            try
            {
                lock (_gate)
                {
                    if (_iconAdded)
                    {
                        var data = CreateData();
                        Shell_NotifyIcon(NIM_DELETE, ref data);
                        _iconAdded = false;
                    }
                }

                if (_hwnd != IntPtr.Zero) PostMessage(_hwnd, WM_DESTROY, IntPtr.Zero, IntPtr.Zero);
                _pump?.Join(TimeSpan.FromSeconds(2));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WindowsNotifier] dispose: {ex.Message}");
            }
            finally
            {
                _ready.Dispose();
            }
        }

        #region Win32

        private delegate IntPtr WndProcDelegate(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NOTIFYICONDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uID;
            public uint uFlags;
            public uint uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public uint dwState;
            public uint dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public uint uTimeoutOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public uint dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSEX
        {
            public int cbSize;
            public uint style;
            public IntPtr lpfnWndProc;
            public int cbClsExtra, cbWndExtra;
            public IntPtr hInstance, hIcon, hCursor, hbrBackground;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpszMenuName;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
            public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public int message;
            public IntPtr wParam, lParam;
            public int time;
            public int pt_x, pt_y;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr ExtractIcon(IntPtr hInst, string file, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr iconName);
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int x, y; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")] private static extern IntPtr SetTimer(IntPtr hWnd, IntPtr id, uint milliseconds, IntPtr callback);
        [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr hWnd, IntPtr id);
        [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu, uint flags, IntPtr id, string text);
        [DllImport("user32.dll")] private static extern bool SetMenuDefaultItem(IntPtr menu, uint item, uint byPosition);
        [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hWnd, IntPtr parameters);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr DefWindowProc(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr DispatchMessage(ref MSG msg);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern void PostQuitMessage(int exitCode);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string moduleName);

        #endregion
    }
}
