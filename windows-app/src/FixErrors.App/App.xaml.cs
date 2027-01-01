using FixErrors.Core;
using FixErrorsAI.Native;
using FixErrorsAI.Services;
using FixErrorsAI.Views;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Win32;

namespace FixErrorsAI;

public partial class App : Application
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string HiddenArgument = "--hidden";
    private const string SectionArgument = "--settings=";
    private static Mutex? _singleInstance;

    internal static AppStore Store { get; private set; } = null!;
    internal static AiService Ai { get; private set; } = null!;
    /// <summary>The offline speech models and what runs them.</summary>
    internal static VoiceModels VoiceModels { get; private set; } = null!;
    internal static LocalVoice LocalVoice { get; private set; } = null!;
    internal static VoiceDownloads VoiceDownloads { get; private set; } = null!;
    internal static ActionRunner Runner { get; private set; } = null!;
    internal static HostWindow Host { get; private set; } = null!;
    /// <summary>Watches the voice trigger (a key combination or mouse button) and two spaces in a row with low-level hooks.</summary>
    internal static InputHook VoiceHook { get; private set; } = null!;
    internal static MainWindow? Main { get; private set; }
    internal static bool Quitting { get; private set; }

    /// <summary>Shortcuts that could not be registered, by shortcut id.</summary>
    internal static Dictionary<string, HotkeyStatus> HotkeyProblems { get; private set; } = new();
    internal static event Action? HotkeysApplied;

    internal static string Version
    {
        get
        {
            var version = typeof(App).Assembly.GetName().Version;
            return version == null ? "1.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }

    public App()
    {
        InitializeComponent();
        // Light or dark is fixed once the first window exists.
        Store = new AppStore();
        Look.ApplyToApp(this, Store.Settings);
        // A tray app must survive a bug in one action; log it and keep running.
        UnhandledException += (_, e) =>
        {
            e.Handled = true;
            Log(e.Exception);
        };
    }

    internal static void Log(Exception error)
    {
        try
        {
            Directory.CreateDirectory(AppStore.DefaultDirectory);
            File.AppendAllText(Path.Combine(AppStore.DefaultDirectory, "error.log"), $"{DateTimeOffset.Now:o}\n{error}\n\n");
        }
        catch (Exception) { }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _singleInstance = new Mutex(true, "FixErrorsAI.SingleInstance" + (AppStore.IsSeparateCopy ? ".Separate" : ""), out var first);
        if (!first)
        {
            if (AppStore.IsSeparateCopy) Environment.Exit(0);
            // Already running in the tray: ask that instance to show its window.
            var running = Win32.FindWindowW(HostWindow.ClassName, null);
            if (running != IntPtr.Zero) Win32.PostMessageW(running, HostWindow.ShowMessage, IntPtr.Zero, IntPtr.Zero);
            Environment.Exit(0);
            return;
        }

        Look.ApplyAccent(this);
        Win32.AllowDarkMenus();
        Ai = new AiService(Store, new ModelLimiter(Store));
        VoiceModels = new VoiceModels(Path.Combine(Store.Directory, "voice"));
        LocalVoice = new LocalVoice(VoiceModels);
        VoiceDownloads = new VoiceDownloads(VoiceModels, LocalVoice);
        Host = new HostWindow(DispatcherQueue.GetForCurrentThread());
        VoiceHook = new InputHook(DispatcherQueue.GetForCurrentThread());
        Runner = new ActionRunner(Store, Ai, LocalVoice, Host);

        Host.HotkeyPressed += id =>
        {
            // The window in front can change a moment before the shortcuts are given up.
            if (!InDisabledApp()) _ = Runner.HandleHotkeyAsync(id);
        };
        Host.ForegroundChanged += ApplyAppBlock;
        Host.CancelPressed += Runner.CancelActive;
        VoiceHook.Edge += Runner.OnVoiceTrigger;
        VoiceHook.UndoLayoutFix += fix => _ = Runner.UndoLayoutFixAsync(fix);
        Host.TrayClicked += ToggleMainWindow;
        Host.ShowRequested += ShowMainWindow;
        Host.TrayMenuRequested += ShowTrayMenu;
        Host.AddTrayIcon(Ui.IconPath, Catalog.AppName);
        ApplyHotkeys();
        ApplyAutoStart(Store.Settings.AutoStart);

        Main = new MainWindow();
        // Started with Windows: stay in the tray until asked for.
        if (!Environment.GetCommandLineArgs().Contains(HiddenArgument, StringComparer.OrdinalIgnoreCase)) Main.Activate();
        if (Environment.GetCommandLineArgs().FirstOrDefault(argument => argument.StartsWith(SectionArgument, StringComparison.Ordinal)) is { } section)
            Main.OpenSettings(section[SectionArgument.Length..]);
    }

    /// <summary>Starts the app again, e.g. to apply a new theme, on the settings section it was on.</summary>
    internal static void Restart(string section)
    {
        var path = Environment.ProcessPath;
        Quitting = true;
        Runner.Shutdown();
        VoiceHook.Dispose();
        Host.Dispose();
        // The new instance must not find this one still holding the single-instance lock.
        try { _singleInstance?.ReleaseMutex(); } catch (Exception) { }
        _singleInstance?.Dispose();
        if (path != null) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path, SectionArgument + section) { UseShellExecute = false });
        Environment.Exit(0);
    }

    internal static void ShowMainWindow()
    {
        if (Main == null) return;
        if (Main.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        Ui.BringToFront(Main);
    }

    internal static void ToggleMainWindow()
    {
        if (Main == null) return;
        if (Main.AppWindow.IsVisible && Win32.GetForegroundWindow() == Ui.Handle(Main)) Main.AppWindow.Hide();
        else ShowMainWindow();
    }

    private static void ShowTrayMenu()
    {
        var choice = Host.ShowMenu(
        [
            new MenuEntry("Open Fix Errors AI", "open"),
            new MenuEntry("Review text…", "review"),
            new MenuEntry("Settings", "settings"),
            MenuEntry.Separator,
            new MenuEntry("Quit", "quit")
        ]);
        switch (choice)
        {
            case "open": ShowMainWindow(); break;
            case "review": Runner.OpenReview(new Captured("", IntPtr.Zero, false), Catalog.FixGrammar); break;
            case "settings": ShowMainWindow(); Main?.Navigate("settings"); break;
            case "quit": Quit(); break;
        }
    }

    internal static void Quit()
    {
        Quitting = true;
        Runner.Shutdown();
        VoiceHook.Dispose();
        Host.Dispose();
        Main?.Close();
        Current.Exit();
    }

    /// <summary>Registers every shortcut from the settings again and remembers which ones failed.</summary>
    internal static void ApplyHotkeys()
    {
        var settings = Store.Settings;
        var hotkeys = Catalog.Hotkeys
            // The voice trigger is not a registered shortcut: the input hooks watch it.
            .Where(hotkey => hotkey.Id != Catalog.HotkeyVoice)
            .Select(hotkey => (hotkey.Id, settings.GetHotkey(hotkey.Id))).ToList();
        foreach (var action in settings.ActionList())
        {
            var id = Catalog.ActionHotkeyPrefix + action.Id;
            hotkeys.Add((id, settings.GetHotkey(id)));
        }
        var problems = Host.ApplyHotkeys(hotkeys);
        var trigger = VoiceTriggerFor(hotkeys, problems);
        VoiceHook.SetTrigger(trigger, settings.VoiceEscCancels);
        VoiceHook.SetLayoutFix(settings.LayoutDoubleSpace, settings.GetHotkey(Catalog.HotkeyUndo));
        Runner.ApplyVoiceSettings(trigger != null);
        HotkeyProblems = problems;
        ApplyAppBlock();
        HotkeysApplied?.Invoke();
    }

    /// <summary>The voice trigger to watch, or null while voice input is off or the trigger cannot be used (noted in <paramref name="problems"/>).</summary>
    private static VoiceTrigger? VoiceTriggerFor(List<(string Id, string Accelerator)> hotkeys, Dictionary<string, HotkeyStatus> problems)
    {
        var settings = Store.Settings;
        var text = settings.GetHotkey(Catalog.HotkeyVoice);
        if (!settings.VoiceEnabled || text.Length == 0) return null;
        if (!VoiceTrigger.TryParse(text, out var trigger))
        {
            problems[Catalog.HotkeyVoice] = HotkeyStatus.Invalid;
            return null;
        }
        // The same keys as another shortcut: that shortcut keeps them.
        var others = hotkeys.Select(hotkey => hotkey.Accelerator).Append(Catalog.CancelHotkey);
        if (others.Any(other => Hotkey.TryParse(other, out var hotkey) && trigger.SameAs(hotkey)))
        {
            problems[Catalog.HotkeyVoice] = HotkeyStatus.Duplicate;
            return null;
        }
        return trigger;
    }

    /// <summary>While a shortcut field has the focus, every shortcut and the voice trigger reach it as plain keys.</summary>
    internal static void SuspendShortcuts()
    {
        Host.SuspendHotkeys();
        VoiceHook.Suspend();
    }

    private static bool InDisabledApp() =>
        Store.Settings.DisabledApps.Count > 0 && Store.Settings.IsAppDisabled(Win32.ProcessName(Win32.GetForegroundWindow()));

    /// <summary>Gives the shortcuts up while a program from Settings → "Apps where it stays off" is in front.</summary>
    internal static void ApplyAppBlock()
    {
        var blocked = InDisabledApp();
        Host.SetBlocked(blocked);
        VoiceHook.SetBlocked(blocked);
        // Asked only when it matters: finding out the program takes a moment.
        VoiceHook.SetLayoutBlocked(Store.Settings.LayoutDoubleSpace && !Catalog.FixesLayoutIn(Win32.ProcessName(Win32.GetForegroundWindow()), blocked));
    }

    /// <summary>Adds or removes the app from the current user's startup programs.</summary>
    internal static bool ApplyAutoStart(bool enabled)
    {
        // The startup entry belongs to the installed app.
        if (AppStore.IsSeparateCopy) return true;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(Catalog.AppName, $"\"{Environment.ProcessPath}\" {HiddenArgument}");
            else key.DeleteValue(Catalog.AppName, false);
            return true;
        }
        catch (Exception error)
        {
            Log(error);
            return false;
        }
    }
}
