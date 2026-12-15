using System;
using System.Windows.Automation;

namespace Snatch.Browser;

internal readonly record struct AddressResult(string? Url, bool UseFallback)
{
    public static AddressResult FromValue(string? value, bool editing, bool available)
    {
        // A focused omnibox may contain unsent keystrokes, even a valid-looking URL.
        // An invalid/empty address (e.g. a new tab) is not a reason to copy anything.
        if (editing) return default;
        if (!available) return new(null, true);
        return BrowserCapture.TryNormalize(value, out var url) ? new(url, false) : default;
    }
}

internal abstract class BrowserAdapter
{
    private static readonly ChromiumAdapter Chromium = new();
    private static readonly FirefoxAdapter Firefox = new();

    internal static BrowserAdapter? ForProcess(string processName)
    {
        string name = processName.ToLowerInvariant();
        if (name.EndsWith(".exe", StringComparison.Ordinal)) name = name[..^4];
        return name switch
        {
            "chrome" or "msedge" or "brave" or "opera" or "opera_gx" or "vivaldi" or
            "chromium" or "thorium" or "ungoogled-chromium" or "googlechrome" or
            "iridium" or "centbrowser" or "yandex" => Chromium,
            "firefox" or "librewolf" or "waterfox" or "zen" or "floorp" => Firefox,
            _ => null
        };
    }

    internal static BrowserAdapter? ForWindow(string processName, string className)
    {
        var adapter = ForProcess(processName);
        if (className == "MozillaWindowClass" && adapter == Firefox) return Firefox;
        // Other Chromium builds can match the native omnibox only. Never send
        // keyboard shortcuts to unknown processes, including Electron apps.
        if (className == "Chrome_WidgetWin_1" && adapter != Firefox) return Chromium;
        return null;
    }

    protected abstract Condition AddressCondition { get; }

    internal AddressResult Read(nint window, int processId)
    {
        var root = AutomationElement.FromHandle(window);
        var field = root.FindFirst(TreeScope.Descendants, AddressCondition);
        if (field == null) return new(null, true);
        if (!IsBrowserField(field, root, processId)) return default;
        if (field.Current.HasKeyboardFocus) return default;
        bool available = field.TryGetCurrentPattern(ValuePattern.Pattern, out var value);
        string? text = available ? ((ValuePattern)value).Current.Value : null;
        return AddressResult.FromValue(text, field.Current.HasKeyboardFocus, available);
    }

    // Never trust a control by its localized label, position or HTML id alone.
    // Reject page text fields, including those masquerading as a browser toolbar.
    internal bool IsBrowserField(AutomationElement field, AutomationElement root, int processId)
    {
        var info = field.Current;
        if (info.ProcessId != processId || info.IsPassword || info.IsOffscreen || !info.IsEnabled ||
            info.ControlType != ControlType.Edit && info.ControlType != ControlType.ComboBox)
            return false;

        bool toolbar = false;
        var parent = field;
        for (int i = 0; i < 20; i++)
        {
            parent = TreeWalker.RawViewWalker.GetParent(parent);
            if (parent == null) return false;
            if (Automation.Compare(parent, root)) return toolbar;
            var current = parent.Current;
            if (current.ControlType == ControlType.Document || current.ControlType == ControlType.Window)
                return false;
            toolbar |= current.ControlType == ControlType.ToolBar ||
                       current.ClassName == "LocationBarView" ||
                       current.AutomationId is "nav-bar" or "urlbar-container";
        }
        return false;
    }
}

internal sealed class ChromiumAdapter : BrowserAdapter
{
    protected override Condition AddressCondition { get; } = new AndCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
        new OrCondition(
            new PropertyCondition(AutomationElement.ClassNameProperty, "OmniboxViewViews"),
            new PropertyCondition(AutomationElement.ClassNameProperty, "OmniboxView"),
            new PropertyCondition(AutomationElement.AutomationIdProperty, "addressEditBox")));
}

internal sealed class FirefoxAdapter : BrowserAdapter
{
    protected override Condition AddressCondition { get; } = new AndCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
        new OrCondition(
            new PropertyCondition(AutomationElement.AutomationIdProperty, "urlbar-input"),
            new PropertyCondition(AutomationElement.AutomationIdProperty, "urlbar-textbox"),
            new PropertyCondition(AutomationElement.AutomationIdProperty, "urlbar")));
}
