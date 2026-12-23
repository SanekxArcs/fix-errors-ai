using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace FixErrorsAI.Services;

/// <summary>
/// Acrylic for a window that is never activated. The built-in backdrop turns into a plain
/// colour in a window without the focus, which for the result message is always. Windows
/// still falls back to a plain colour when transparency effects are off or saving power.
/// </summary>
internal sealed partial class ActiveAcrylic : SystemBackdrop
{
    private DesktopAcrylicController? _controller;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        _controller = new DesktopAcrylicController();
        _controller.SetSystemBackdropConfiguration(new SystemBackdropConfiguration
        {
            IsInputActive = true,
            Theme = Look.IsDark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light
        });
        _controller.AddSystemBackdropTarget(target);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        base.OnTargetDisconnected(target);
        _controller?.RemoveSystemBackdropTarget(target);
        _controller?.Dispose();
        _controller = null;
    }
}
