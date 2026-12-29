using System.Windows.Automation;
using DesktopAgent.Core.Models;

namespace DesktopAgent.Automation.UIAutomation;

public sealed class UiAutomationService
{
    public IReadOnlyList<AccessibleControlInfo> Inspect(IntPtr handle, string? nameContains, int maxControls)
    {
        maxControls = Math.Clamp(maxControls <= 0 ? 80 : maxControls, 1, 200);
        var root = handle == IntPtr.Zero
            ? AutomationElement.FocusedElement ?? AutomationElement.RootElement
            : AutomationElement.FromHandle(handle);

        if (root is null)
        {
            return [];
        }

        var results = new List<AccessibleControlInfo>();
        var walker = TreeWalker.ControlViewWalker;
        Walk(root, walker, nameContains, results, maxControls, depth: 0);
        return results;
    }

    public AutomationElement? FindControl(IntPtr handle, string? name, string? automationId, string? controlType)
    {
        var root = handle == IntPtr.Zero
            ? AutomationElement.RootElement
            : AutomationElement.FromHandle(handle);
        if (root is null)
        {
            return null;
        }

        Condition condition = Condition.TrueCondition;
        if (!string.IsNullOrWhiteSpace(automationId))
        {
            condition = new PropertyCondition(AutomationElement.AutomationIdProperty, automationId);
        }
        else if (!string.IsNullOrWhiteSpace(name))
        {
            condition = new PropertyCondition(AutomationElement.NameProperty, name);
        }

        var found = root.FindFirst(TreeScope.Descendants, condition);
        if (found is null)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(controlType) &&
            !found.Current.ControlType.ProgrammaticName.EndsWith(controlType, StringComparison.OrdinalIgnoreCase) &&
            !found.Current.LocalizedControlType.Equals(controlType, StringComparison.OrdinalIgnoreCase))
        {
            return root.FindFirst(TreeScope.Descendants, new AndCondition(
                condition,
                new PropertyCondition(AutomationElement.LocalizedControlTypeProperty, controlType)));
        }

        return found;
    }

    public bool InvokeOrClick(AutomationElement element)
    {
        if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var invokeObj) && invokeObj is InvokePattern invoke)
        {
            invoke.Invoke();
            return true;
        }

        if (element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggleObj) && toggleObj is TogglePattern toggle)
        {
            toggle.Toggle();
            return true;
        }

        if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selectObj) && selectObj is SelectionItemPattern select)
        {
            select.Select();
            return true;
        }

        var point = element.GetClickablePoint();
        return !double.IsNaN(point.X);
    }

    public bool TrySetValue(AutomationElement element, string text)
    {
        if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var valueObj) && valueObj is ValuePattern value && !value.Current.IsReadOnly)
        {
            value.SetValue(text);
            return true;
        }

        element.SetFocus();
        return false;
    }

    private static void Walk(
        AutomationElement element,
        TreeWalker walker,
        string? nameContains,
        List<AccessibleControlInfo> results,
        int maxControls,
        int depth)
    {
        if (results.Count >= maxControls || depth > 12)
        {
            return;
        }

        try
        {
            var current = element.Current;
            var name = current.Name ?? string.Empty;
            if (string.IsNullOrWhiteSpace(nameContains) || name.Contains(nameContains, StringComparison.OrdinalIgnoreCase))
            {
                var rect = current.BoundingRectangle;
                results.Add(new AccessibleControlInfo
                {
                    AutomationId = current.AutomationId ?? string.Empty,
                    Name = name,
                    ControlType = current.LocalizedControlType ?? current.ControlType.ProgrammaticName,
                    ClassName = current.ClassName ?? string.Empty,
                    IsEnabled = current.IsEnabled,
                    IsOffscreen = current.IsOffscreen,
                    Value = TryReadValue(element),
                    X = (int)rect.X,
                    Y = (int)rect.Y,
                    Width = (int)rect.Width,
                    Height = (int)rect.Height
                });
            }
        }
        catch (ElementNotAvailableException)
        {
            return;
        }

        AutomationElement? child;
        try
        {
            child = walker.GetFirstChild(element);
        }
        catch (ElementNotAvailableException)
        {
            return;
        }

        while (child is not null && results.Count < maxControls)
        {
            Walk(child, walker, nameContains, results, maxControls, depth + 1);
            try
            {
                child = walker.GetNextSibling(child);
            }
            catch (ElementNotAvailableException)
            {
                break;
            }
        }
    }

    private static string TryReadValue(AutomationElement element)
    {
        try
        {
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var valueObj) && valueObj is ValuePattern value)
            {
                return value.Current.Value ?? string.Empty;
            }
        }
        catch (Exception)
        {
            return string.Empty;
        }

        return string.Empty;
    }
}
