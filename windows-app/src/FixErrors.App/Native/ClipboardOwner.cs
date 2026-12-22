using System.Runtime.InteropServices;

namespace FixErrorsAI.Native;

/// <summary>
/// A message-only window that owns the clipboard while a result is offered for pasting.
///
/// The text is offered by delayed rendering: the clipboard only holds a promise, and
/// Windows asks this window for the text the moment a program reads it. That is how a
/// paste knows the target really took the text, and so when the user's own clipboard
/// can be put back. It must live on a thread with a message loop (the UI thread).
/// </summary>
internal sealed class ClipboardOwner : IDisposable
{
    private const string ClassName = "FixErrorsAI.Clipboard";
    private readonly WndProc _proc; // kept alive for the lifetime of the window
    private string? _offered;
    private bool _armed;

    public IntPtr Handle { get; }

    /// <summary>A program read the offered text after <see cref="Arm"/>.</summary>
    public bool Read { get; private set; }

    /// <summary>This window still owns the clipboard: nothing was copied since the text was offered.</summary>
    public bool OwnsClipboard => Win32.GetClipboardOwner() == Handle;

    public ClipboardOwner()
    {
        _proc = WindowProc;
        var instance = Win32.GetModuleHandleW(null);
        var wc = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
            hInstance = instance,
            lpszClassName = ClassName
        };
        Win32.RegisterClassExW(ref wc);
        Handle = Win32.CreateWindowExW(0, ClassName, "", 0, 0, 0, 0, 0, Win32.HWND_MESSAGE, IntPtr.Zero, instance, IntPtr.Zero);
        if (Handle == IntPtr.Zero) throw new InvalidOperationException("Could not create the clipboard window.");
    }

    private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            switch (msg)
            {
                case Win32.WM_RENDERFORMAT:
                    // The reading program holds the clipboard open; only the data is handed over.
                    if (_offered != null && (uint)wParam.ToInt64() == Win32.CF_UNICODETEXT && ClipboardText.PutText(_offered) && _armed)
                        Read = true;
                    return IntPtr.Zero;
                case Win32.WM_RENDERALLFORMATS:
                    // The window is going away with the text not read yet: leave the text itself behind.
                    if (_offered != null && Win32.OpenClipboard(hWnd))
                    {
                        if (Win32.GetClipboardOwner() == hWnd) ClipboardText.PutText(_offered);
                        Win32.CloseClipboard();
                    }
                    return IntPtr.Zero;
                case Win32.WM_DESTROYCLIPBOARD:
                    // Someone (maybe this app) emptied the clipboard: the offer is over.
                    _offered = null;
                    return IntPtr.Zero;
            }
        }
        catch (Exception)
        {
            // An exception must never cross back into native code.
        }
        return Win32.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    /// <summary>Empties the clipboard and offers the text, kept out of the clipboard history.</summary>
    public bool Offer(string text)
    {
        if (!ClipboardText.Open(Handle)) return false;
        try
        {
            Win32.EmptyClipboard(); // tells the earlier owner, maybe this window, that its offer is over
            _offered = text;
            _armed = false;
            Read = false;
            // A null handle offers the format; Windows asks for it on WM_RENDERFORMAT.
            Win32.SetClipboardData(Win32.CF_UNICODETEXT, IntPtr.Zero);
            ClipboardText.MarkPrivate();
            return true;
        }
        finally { Win32.CloseClipboard(); }
    }

    /// <summary>
    /// From now on a read counts as the target's. An earlier read is a clipboard monitor that
    /// ignores the privacy marks; the target's later read then goes unseen and the paste ends
    /// as "left on the clipboard", which keeps the text safe.
    /// </summary>
    public void Arm()
    {
        Read = false;
        _armed = true;
    }

    /// <summary>Turns the offer into the text itself, so it stays on the clipboard for a manual paste.</summary>
    public void Materialize()
    {
        var text = _offered;
        if (text == null || !OwnsClipboard || !ClipboardText.Open(Handle)) return;
        try
        {
            if (Win32.GetClipboardOwner() == Handle) ClipboardText.PutText(text);
        }
        finally { Win32.CloseClipboard(); }
    }

    public void Dispose() => Win32.DestroyWindow(Handle);
}
