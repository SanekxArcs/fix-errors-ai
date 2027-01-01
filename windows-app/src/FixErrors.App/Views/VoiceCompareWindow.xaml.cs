using System.Diagnostics;
using FixErrors.Core;
using FixErrorsAI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FixErrorsAI.Views;

/// <summary>One recording written down by every engine that is ready, word for word, with the time each took.</summary>
internal sealed partial class VoiceCompareWindow : Window
{
    private readonly CancellationTokenSource _cancel = new();
    private readonly byte[] _pcm;

    public VoiceCompareWindow(byte[] pcm)
    {
        InitializeComponent();
        _pcm = pcm;
        Ui.MakeToolWindow(this, "Compare speech recognition");
        Ui.SizeAndCenter(this, 560, 560);
        About.Text = $"Your last recording, {AudioFeed.Duration(pcm.Length).TotalSeconds:0.0} s, written down word for word. The grammar is not fixed here.";
        Closed += (_, _) => _cancel.Cancel();
        _ = RunAsync();
    }

    private async Task RunAsync()
    {
        var language = VoiceEngines.Language(App.Store.Settings.VoiceLanguage);
        var online = new List<Task>();
        var local = new List<Func<Task>>();
        foreach (var engine in VoiceEngines.All)
        {
            var title = engine.Id == VoiceEngines.TinyAsr ? $"{engine.Label}, {VoiceEngines.LanguageLabel(language)}" : engine.Label;
            var card = AddCard(title);
            if (engine.IsLocal)
            {
                if (!App.LocalVoice.IsReady(engine)) card("Not downloaded.", null, false);
                else local.Add(() => FillAsync(card, async () =>
                {
                    var result = await App.LocalVoice.TranscribeAsync(engine, language, _pcm, _cancel.Token);
                    return (result.Text, result.Milliseconds);
                }));
            }
            else if (string.IsNullOrWhiteSpace(App.Store.Settings.GeminiApiKey)) card("Needs an API key.", null, false);
            else online.Add(FillAsync(card, async () =>
            {
                var watch = Stopwatch.StartNew();
                var result = await App.Ai.TranscribeAsync(Wav.FromPcm16(_pcm), cleanUp: false, _cancel.Token);
                return (result.Text.Trim(), watch.ElapsedMilliseconds);
            }));
        }
        // One after another, so they do not slow each other down.
        foreach (var run in local) await run();
        await Task.WhenAll(online);
    }

    private delegate void Show(string text, long? milliseconds, bool usable);

    private static async Task FillAsync(Show card, Func<Task<(string Text, long Milliseconds)>> run)
    {
        try
        {
            var (text, milliseconds) = await run();
            card(text.Length > 0 ? text : "Nothing heard.", milliseconds, text.Length > 0);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { card(error.Message, null, false); }
    }

    private Show AddCard(string title)
    {
        var head = new Grid { ColumnSpacing = 10 };
        foreach (var width in new[] { new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        head.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        var time = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Brush("TextFillColorSecondaryBrush") };
        Grid.SetColumn(time, 1);
        head.Children.Add(time);
        var copy = new Button { Content = "Copy", Padding = new Thickness(10, 3, 10, 4), Visibility = Visibility.Collapsed };
        Grid.SetColumn(copy, 2);
        head.Children.Add(copy);

        var body = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Visibility = Visibility.Collapsed };
        var busy = new ProgressBar { IsIndeterminate = true };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(head);
        panel.Children.Add(busy);
        panel.Children.Add(body);
        Results.Children.Add(new Border { Style = (Style)Application.Current.Resources["Card"], Child = panel });

        copy.Click += (_, _) => Ui.Copy(body.Text);
        return (text, milliseconds, usable) =>
        {
            if (_cancel.IsCancellationRequested) return;
            busy.Visibility = Visibility.Collapsed;
            body.Visibility = Visibility.Visible;
            body.Text = text;
            if (!usable) body.Foreground = Ui.Brush("TextFillColorSecondaryBrush");
            time.Text = milliseconds is { } ms ? $"{ms / 1000.0:0.00} s" : "";
            copy.Visibility = usable ? Visibility.Visible : Visibility.Collapsed;
        };
    }

    private void Close_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Close();
    }
}
