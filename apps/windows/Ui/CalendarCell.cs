using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace VolturaWeekNumber.Ui;

// Border does not expose a UI Automation peer by default. Keep the calendar's
// nested day/week targets readable and focusable without nesting buttons.
public sealed class CalendarCell : Border
{
    protected override AutomationPeer OnCreateAutomationPeer() => new CellPeer(this);

    private sealed class CellPeer(CalendarCell owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(CalendarCell);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;
    }
}
