using System.Runtime.InteropServices;

namespace FixErrorsAI.Native;

/// <summary>Asks Windows (UI Automation) whether the field with the focus is a password field.</summary>
internal static class PasswordField
{
    private const int IsPasswordProperty = 30019;

    /// <summary>
    /// Runs in the background: the app in front answers this and may be slow. False also when
    /// the app does not say what has the focus.
    /// </summary>
    public static Task<bool> HasFocusAsync() => Task.Run(() =>
    {
        IUIAutomationElement? element = null;
        try
        {
            element = Automation.Value.GetFocusedElement();
            return element?.GetCurrentPropertyValue(IsPasswordProperty) is true;
        }
        catch (Exception) { return false; }
        finally { if (element != null) Marshal.ReleaseComObject(element); }
    });

    private static readonly Lazy<IUIAutomation> Automation = new(() =>
        (IUIAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("ff48dba4-60ef-4201-aa87-54103eef594e"))!)!);

    // Only the methods used here are declared in full; the others keep the order of the interface.
    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        void CompareElements();
        void CompareRuntimeIds();
        void GetRootElement();
        void ElementFromHandle();
        void ElementFromPoint();
        IUIAutomationElement? GetFocusedElement();
    }

    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        void SetFocus();
        void GetRuntimeId();
        void FindFirst();
        void FindAll();
        void FindFirstBuildCache();
        void FindAllBuildCache();
        void BuildUpdatedCache();
        [return: MarshalAs(UnmanagedType.Struct)] object? GetCurrentPropertyValue(int property);
    }
}
