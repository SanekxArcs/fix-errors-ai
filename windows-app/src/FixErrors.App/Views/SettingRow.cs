using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FixErrorsAI.Views;

/// <summary>
/// One row of Settings, laid out like the ones in Windows' own Settings: icon, name and
/// explanation on the left, the control on the right. Its template is in App.xaml.
/// </summary>
public sealed partial class SettingRow : ContentControl
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(string), typeof(SettingRow), new PropertyMetadata("", (row, _) => ((SettingRow)row).NameContent()));
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description), typeof(string), typeof(SettingRow), new PropertyMetadata("", (row, _) => ((SettingRow)row).Update()));
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(SettingRow), new PropertyMetadata("", (row, _) => ((SettingRow)row).Update()));

    public string Header { get => (string)GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }

    public SettingRow() => IsTabStop = false;

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        Update();
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        NameContent();
    }

    private void Update()
    {
        if (GetTemplateChild("DescriptionText") is FrameworkElement description)
            description.Visibility = Description.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (GetTemplateChild("Icon") is FrameworkElement icon)
            icon.Visibility = Glyph.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // The name on the left is what a screen reader has to say for the control on the right.
    private void NameContent()
    {
        if (Content is Control control && Header.Length > 0) AutomationProperties.SetName(control, Header);
    }
}
