using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Pepout.App.Services;

/// <summary>
/// Windows-Meldung über das Infobereich-Symbol (Ballon/Toast). Das Symbol erscheint nur kurz, solange die Meldung angezeigt wird.
/// Kein Zusatzpaket nötig: direkter Aufruf von Shell_NotifyIcon.
/// </summary>
public sealed class TrayNotifier : IDisposable
{
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    private const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10;
    private const uint NIIF_INFO = 1;
    private const int WM_APP_TRAY = 0x8001, NIN_BALLOONUSERCLICK = 0x405;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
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

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);

    private readonly Window _window;
    private readonly DispatcherTimer _remove = new() { Interval = TimeSpan.FromSeconds(25) };
    private HwndSource? _source;
    private System.Drawing.Icon? _icon;
    private bool _added;

    /// <summary>Klick auf die Meldung.</summary>
    public event Action? Clicked;

    public TrayNotifier(Window window)
    {
        _window = window;
        _remove.Tick += (_, _) => Remove();
    }

    /// <summary>Zeigt eine Meldung. Fehler (z. B. Meldungen im Fokusassistenten abgeschaltet) werden bewusst verschluckt.</summary>
    public void Show(string title, string text)
    {
        try
        {
            var handle = new WindowInteropHelper(_window).Handle;
            if (handle == IntPtr.Zero) return;
            if (_source is null)
            {
                _source = HwndSource.FromHwnd(handle);
                _source?.AddHook(Hook);
            }
            _icon ??= System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? "") ?? System.Drawing.SystemIcons.Application;

            var data = Data(handle);
            if (!_added)
            {
                data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
                _added = Shell_NotifyIcon(NIM_ADD, ref data);
            }
            data.uFlags = NIF_INFO;
            data.szInfoTitle = Trim(title, 63);
            data.szInfo = Trim(text, 255);
            data.dwInfoFlags = NIIF_INFO;
            Shell_NotifyIcon(NIM_MODIFY, ref data);
            _remove.Stop();
            _remove.Start();
        }
        catch { /* Meldungen sind nicht kritisch */ }
    }

    private NOTIFYICONDATA Data(IntPtr handle) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = handle, uID = 1, uCallbackMessage = WM_APP_TRAY,
        hIcon = _icon!.Handle, szTip = "PEPOUT", szInfo = "", szInfoTitle = "",
    };

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_APP_TRAY && (lParam.ToInt64() & 0xFFFF) == NIN_BALLOONUSERCLICK)
        {
            handled = true;
            Clicked?.Invoke();
        }
        return IntPtr.Zero;
    }

    private void Remove()
    {
        _remove.Stop();
        if (!_added) return;
        try
        {
            var handle = new WindowInteropHelper(_window).Handle;
            var data = Data(handle);
            Shell_NotifyIcon(NIM_DELETE, ref data);
        }
        catch { /* egal */ }
        _added = false;
    }

    public void Dispose()
    {
        Remove();
        _source?.RemoveHook(Hook);
        _icon?.Dispose();
    }
}
