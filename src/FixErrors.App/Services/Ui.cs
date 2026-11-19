using FixErrors.Core;
using FixErrorsAI.Native;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using Windows.UI.Core;

namespace FixErrorsAI.Services;

/// <summary>Small UI helpers shared by the windows and pages.</summary>
internal static class Ui
{
    public static IntPtr Handle(Window window) => WinRT.Interop.WindowNative.GetWindowHandle(window);

    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    public static string IconPath => Path.Combine(AppContext.BaseDirectory, "Assets", "icon.ico");

    /// <summary>Sizes a window in device-independent pixels and centres it on the monitor of <paramref name="near"/> (or the cursor).</summary>
    public static void SizeAndCenter(Window window, double width, double height, IntPtr near = default)
    {
        var (work, scale) = Win32.MonitorFor(near);
        var w = (int)Math.Min(width * scale, work.Right - work.Left - 32);
        var h = (int)Math.Min(height * scale, work.Bottom - work.Top - 32);
        window.AppWindow.MoveAndResize(new RectInt32(
            work.Left + (work.Right - work.Left - w) / 2,
            work.Top + (work.Bottom - work.Top - h) / 2, w, h));
    }

    /// <summary>A compact always-on-top tool window, as used by Review and Reply Assist.</summary>
    public static void MakeToolWindow(Window window, string title)
    {
        window.Title = title;
        window.SystemBackdrop = new MicaBackdrop();
        Look.ApplyToWindow(window);
        window.AppWindow.SetIcon(IconPath);
        // The system caption does not follow the app theme by itself (DWMWA_USE_IMMERSIVE_DARK_MODE).
        var dark = Application.Current.RequestedTheme == ApplicationTheme.Dark ? 1 : 0;
        Win32.DwmSetWindowAttribute(Handle(window), 20, ref dark, sizeof(int));
        if (window.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }
    }

    public static void BringToFront(Window window)
    {
        window.AppWindow.Show();
        window.Activate();
        Win32.SetForegroundWindow(Handle(window));
    }

    public static bool Copy(string text) => ClipboardText.Set(text);

    public static void Select(ComboBox box, string? tag)
    {
        foreach (var item in box.Items)
        {
            if (item is ComboBoxItem { Tag: string value } && value == tag) { box.SelectedItem = item; return; }
        }
    }

    public static string TagOf(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? "";

    public static ComboBoxItem Item(string label, string tag) => new() { Content = label, Tag = tag };

    public static void FillActions(ComboBox box, bool includeReplyAssist)
    {
        var settings = App.Store.Settings;
        var previous = TagOf(box);
        box.Items.Clear();
        foreach (var action in settings.ActionList())
        {
            if (!includeReplyAssist && action.Id == Catalog.ReplyAssist) continue;
            box.Items.Add(Item(settings.ActionLabel(action.Id), action.Id));
        }
        Select(box, previous);
        if (box.SelectedItem == null) Select(box, Catalog.FixGrammar);
        if (box.SelectedItem == null && box.Items.Count > 0) box.SelectedIndex = 0;
    }

    // "Just now" / "5 min ago" / "2 h ago" / "Yesterday" / short date.
    public static string RelativeTime(DateTimeOffset date)
    {
        var now = DateTimeOffset.Now;
        var diff = now - date;
        if (diff < TimeSpan.FromMinutes(1)) return "Just now";
        if (diff < TimeSpan.FromHours(1)) return $"{(int)diff.TotalMinutes} min ago";
        if (diff < TimeSpan.FromHours(24)) return $"{(int)diff.TotalHours} h ago";
        var local = date.ToLocalTime();
        if (local.Date >= now.Date.AddDays(-1)) return "Yesterday";
        return local.ToString(local.Year == now.Year ? "MMM d" : "MMM d, yyyy");
    }

    public static string Duration(long totalMs)
    {
        var seconds = totalMs / 1000.0;
        if (seconds < 60) return $"{seconds:0.0}s";
        return $"{(int)(seconds / 60)}m {Math.Round(seconds % 60)}s";
    }

    public static string Plural(long count, string word) => $"{count:N0} {word}{(count == 1 ? "" : "s")}";

    // ── Diff rendering ──────────────────────────────────────────────────────

    /// <summary>
    /// Writes one side of a diff into a text block: the original with what the fix
    /// removed, or the result with what it added, highlighted.
    /// </summary>
    public static void FillDiff(TextBlock block, IReadOnlyList<DiffOp> ops, DiffType changeType)
    {
        block.Inlines.Clear();
        block.TextHighlighters.Clear();
        var removed = changeType == DiffType.Del;
        var highlighter = new TextHighlighter
        {
            Background = Brush(removed ? "SystemFillColorCriticalBackgroundBrush" : "SystemFillColorSuccessBackgroundBrush"),
            Foreground = Brush(removed ? "SystemFillColorCriticalBrush" : "SystemFillColorSuccessBrush")
        };
        var position = 0;
        var text = new System.Text.StringBuilder();
        var type = DiffType.Eq;

        void Flush()
        {
            if (text.Length == 0) return;
            var run = new Run { Text = text.ToString() };
            if (type != DiffType.Eq)
            {
                if (removed) run.TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough;
                run.FontWeight = FontWeights.SemiBold;
                highlighter.Ranges.Add(new TextRange { StartIndex = position, Length = text.Length });
            }
            block.Inlines.Add(run);
            position += text.Length;
            text.Clear();
        }

        foreach (var op in ops)
        {
            if (op.Type != DiffType.Eq && op.Type != changeType) continue;
            if (op.Type != type) { Flush(); type = op.Type; }
            text.Append(op.Token);
        }
        Flush();
        if (highlighter.Ranges.Count > 0) block.TextHighlighters.Add(highlighter);
    }

    /// <summary>A short run of text marked as removed or added, for the mistakes list.</summary>
    public static void AppendMarked(TextBlock block, string text, bool? removed)
    {
        if (text.Length == 0) return;
        var start = block.Inlines.OfType<Run>().Sum(run => run.Text.Length);
        var run = new Run { Text = text };
        if (removed != null)
        {
            if (removed == true) run.TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough;
            run.FontWeight = FontWeights.SemiBold;
            var highlighter = new TextHighlighter
            {
                Background = Brush(removed == true ? "SystemFillColorCriticalBackgroundBrush" : "SystemFillColorSuccessBackgroundBrush"),
                Foreground = Brush(removed == true ? "SystemFillColorCriticalBrush" : "SystemFillColorSuccessBrush")
            };
            highlighter.Ranges.Add(new TextRange { StartIndex = start, Length = text.Length });
            block.TextHighlighters.Add(highlighter);
        }
        block.Inlines.Add(run);
    }

    // ── Shortcut field ──────────────────────────────────────────────────────

    private static bool Down(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    /// <summary>
    /// A field that records the next key combination pressed in it.
    /// Backspace or Delete clears the shortcut.
    /// </summary>
    public static TextBox HotkeyBox(string value, Action<string> commit)
    {
        var box = new TextBox
        {
            Text = value,
            IsReadOnly = true,
            PlaceholderText = "Not set",
            Width = 190,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            IsSpellCheckEnabled = false
        };
        ToolTipService.SetToolTip(box, "Click, then press the new shortcut. Backspace clears it.");
        var committed = value;
        // While the field has focus the app's own hotkeys are off; otherwise pressing
        // an existing shortcut would run its action instead of being recorded.
        box.GotFocus += (_, _) => App.Host.SuspendHotkeys();
        box.LostFocus += (_, _) => { box.Text = committed; App.ApplyHotkeys(); };
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Tab) return;
            e.Handled = true;
            var modifiers = HotkeyModifiers.None;
            if (Down(VirtualKey.Control)) modifiers |= HotkeyModifiers.Ctrl;
            if (Down(VirtualKey.Menu)) modifiers |= HotkeyModifiers.Alt;
            if (Down(VirtualKey.Shift)) modifiers |= HotkeyModifiers.Shift;
            if (Down(VirtualKey.LeftWindows) || Down(VirtualKey.RightWindows)) modifiers |= HotkeyModifiers.Win;

            if (modifiers == HotkeyModifiers.None && e.Key is VirtualKey.Back or VirtualKey.Delete)
            {
                committed = "";
                box.Text = "";
                commit("");
                return;
            }
            var name = Hotkey.KeyName((uint)e.Key);
            if (name == null || modifiers == HotkeyModifiers.None)
            {
                // Only modifiers so far (or a bare key): show progress, keep the saved value.
                box.Text = modifiers == HotkeyModifiers.None ? committed : new Hotkey(modifiers, 0).ToString().Replace("0x00", "…");
                return;
            }
            committed = new Hotkey(modifiers, (uint)e.Key).ToString();
            box.Text = committed;
            commit(committed);
        };
        return box;
    }
}
