using FixErrors.Core;
using FixErrorsAI.Native;
using FixErrorsAI.Views;
using Microsoft.UI.Xaml;

namespace FixErrorsAI.Services;

// Undo of the last change. The app that was edited takes its own paste back (Ctrl+Z), so this
// is only offered while the paste is still the last thing that happened there: typing,
// clicking somewhere else or switching windows ends the offer.
internal sealed partial class ActionRunner
{
    private const string UndoLabel = "Undo";
    private const int UndoOfferMs = 60000, UndoWatchMs = 40, UndoGraceMs = 400;

    /// <param name="Original">What the text was before; empty for dictation.</param>
    private sealed record LastEdit(IntPtr Target, string Original);

    private LastEdit? _lastEdit;
    private DispatcherTimer? _undoWatch;
    private long _undoEnds, _undoWithdrawn;

    private void OfferUndo(IntPtr target, string original)
    {
        _lastEdit = new LastEdit(target, original);
        _undoWithdrawn = 0;
        _undoEnds = Environment.TickCount64 + UndoOfferMs;
        // Forget what was pressed before now, the paste itself included.
        PressedSomethingElse();
        if (_undoWatch == null)
        {
            _undoWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(UndoWatchMs) };
            _undoWatch.Tick += (_, _) => WatchUndo();
        }
        _undoWatch.Start();
    }

    private void WatchUndo()
    {
        if (_lastEdit is not { } edit) { _undoWatch?.Stop(); return; }
        var pressed = PressedSomethingElse();
        if (pressed || Environment.TickCount64 > _undoEnds || Win32.GetForegroundWindow() != edit.Target) WithdrawUndo();
    }

    private void WithdrawUndo()
    {
        _undoWatch?.Stop();
        if (_undoWithdrawn == 0) _undoWithdrawn = Environment.TickCount64;
        _toast?.RemoveButton(UndoLabel);
    }

    /// <summary>
    /// A key or mouse button went down since the last call, other than a modifier or a click on the
    /// message itself. Only that something was pressed is looked at, never what.
    /// </summary>
    private bool PressedSomethingElse()
    {
        var pressed = false;
        for (var key = 0x01; key <= 0xFE; key++)
        {
            // Every key is asked, so none is left over for the next call.
            if ((Win32.GetAsyncKeyState(key) & 1) == 0) continue;
            if (key is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or >= 0xA0 and <= 0xA5 or 0xE8) continue;
            if (key <= 0x06 && key != 0x03 && Win32.GetCursorPos(out var point) && _toast?.Contains(point) == true) continue;
            pressed = true;
        }
        return pressed;
    }

    /// <summary>Types the words two spaces have just fixed again as they were.</summary>
    internal async Task UndoLayoutFixAsync(TypedLayoutFix typed)
    {
        await SelectionService.ReleaseModifiersAsync();
        App.VoiceHook.Retype(typed with { Fix = typed.Fix.Undo() });
    }

    private async Task UndoLastAsync()
    {
        // The words two spaces have just fixed: taken back without a message.
        if (App.VoiceHook.TakeLayoutFix() is { } typed)
        {
            await UndoLayoutFixAsync(typed);
            return;
        }
        var edit = _lastEdit;
        // The undo shortcut is itself a key press, so an offer withdrawn a moment ago still counts.
        var expired = _undoWithdrawn != 0 && Environment.TickCount64 - _undoWithdrawn > UndoGraceMs;
        _lastEdit = null;
        _undoWatch?.Stop();
        if (edit == null || expired || _job != null || !await SelectionService.UndoAsync(edit.Target))
        {
            Toast.Show(ToastKind.Info, "Nothing to undo", "Undo works right after a change, before you type or click somewhere else.", 4000);
            return;
        }
        if (edit.Original.Length == 0)
        {
            Toast.Show(ToastKind.Success, "Change undone", "", 3000);
            return;
        }
        Toast.Show(ToastKind.Success, "Change undone", "If your text did not come back, copy the original.", 5000,
            new ToastButton("Copy original", () => CopyFromToast(edit.Original)));
    }

    private void CopyFromToast(string text)
    {
        if (Ui.Copy(text)) Toast.Show(ToastKind.Success, "Copied", "Paste it where you need it.", 3000);
        else Toast.Show(ToastKind.Error, "Not copied", "The clipboard is in use by another app.", 5000);
    }
}
