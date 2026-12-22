using System.Diagnostics;
using FixErrors.Core;
using FixErrorsAI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FixErrorsAI.Views;

// The list of programs in which the shortcuts are switched off.
internal sealed partial class SettingsPage
{
    /// <summary>Programs that have a window right now, as "chrome.exe".</summary>
    private static List<string> RunningApps()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.Id != Environment.ProcessId && process.MainWindowHandle != IntPtr.Zero)
                    names.Add(Settings.AppKey(process.ProcessName) + ".exe");
            }
            catch (Exception) { } // a system process that cannot be read
            finally { process.Dispose(); }
        }
        return names.ToList();
    }

    private void RenderApps()
    {
        var typed = AppBox.Text;
        AppBox.Items.Clear();
        foreach (var name in RunningApps().Where(name => !S.IsAppDisabled(name))) AppBox.Items.Add(name);
        AppBox.Text = typed;

        AppList.Children.Clear();
        foreach (var app in S.DisabledApps.Select(Settings.AppKey).Where(key => key.Length > 0).Distinct().OrderBy(key => key, StringComparer.Ordinal))
        {
            var grid = new Grid { ColumnSpacing = 12 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new TextBlock { Text = app + ".exe", VerticalAlignment = VerticalAlignment.Center });
            var remove = new Button { Content = "Remove" };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, $"Remove {app}.exe");
            remove.Click += (_, _) =>
            {
                S.DisabledApps.RemoveAll(item => Settings.AppKey(item) == app);
                SaveApps();
            };
            Grid.SetColumn(remove, 1);
            grid.Children.Add(remove);
            AppList.Children.Add(grid);
        }
        NoApps.Visibility = S.DisabledApps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddApp(string? name)
    {
        var key = Settings.AppKey(name);
        AppBox.SelectedItem = null;
        AppBox.Text = "";
        // Switching the app off inside its own windows would only break the Settings page.
        if (key.Length == 0 || key == Settings.AppKey(Environment.ProcessPath) || S.IsAppDisabled(key)) return;
        S.DisabledApps.Add(key);
        SaveApps();
    }

    private void SaveApps()
    {
        App.Store.SaveSettings();
        App.Main?.FlashSaved();
        App.ApplyAppBlock();
        RenderApps();
    }

    private void AddApp_Click(object sender, RoutedEventArgs e) => AddApp(AppBox.Text);

    private void AppBox_TextSubmitted(ComboBox sender, ComboBoxTextSubmittedEventArgs args)
    {
        args.Handled = true;
        AddApp(args.Text);
    }
}
