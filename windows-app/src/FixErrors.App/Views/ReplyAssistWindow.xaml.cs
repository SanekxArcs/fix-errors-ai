using FixErrorsAI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

namespace FixErrorsAI.Views;

/// <summary>Asks for the conversation being replied to, then hands back to the app the draft came from.</summary>
internal sealed partial class ReplyAssistWindow : Window
{
    private readonly Func<string, Task> _submit;
    private bool _submitted;

    public ReplyAssistWindow(Captured captured, Func<string, Task> submit)
    {
        InitializeComponent();
        _submit = submit;
        Ui.MakeToolWindow(this, "Reply Assist");
        Ui.SizeAndCenter(this, 460, 470, captured.Target);
        Draft.Text = captured.Text.Trim();
        ContextBox.Loaded += (_, _) => ContextBox.Focus(FocusState.Programmatic);
    }

    private void Submit()
    {
        if (_submitted) return;
        _submitted = true;
        var context = ContextBox.Text.ReplaceLineEndings("\n").Trim();
        Close();
        _ = _submit(context);
    }

    private void Submit_Click(object sender, RoutedEventArgs e) => Submit();
    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Submit_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Submit();
    }

    private void Close_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Close();
    }
}
