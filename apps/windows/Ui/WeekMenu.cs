using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using VolturaWeekNumber.Features.Calendar;

namespace VolturaWeekNumber.Ui;

internal static class WeekMenu
{
    internal static void Fill(ContextMenu menu, Func<WeekReferenceFormat, string> preview, Action<WeekReferenceFormat> copy)
    {
        menu.Items.Clear();

        var strings = Strings.Current;

        void Add(WeekReferenceFormat format, string label)
        {
            var value = preview(format);

            if (value.Length == 0)
            {
                return;
            }

            var item = new MenuItem
            {
                Header = label,
                Tag = format.ToString(),
                ToolTip = value,
                Style = (Style)Application.Current.FindResource("ThemedMenuItem"),
            };

            AutomationProperties.SetHelpText(item, value);
            item.Click += (_, _) => copy(format);
            menu.Items.Add(item);
        }

        string Sample(WeekReferenceFormat format) => preview(format).Replace(Environment.NewLine, " / ", StringComparison.Ordinal);

        Add(WeekReferenceFormat.Localized, strings["CopyWeekReference"]);
        Add(WeekReferenceFormat.Number, $"{strings["WeekTab"]}   ·   {Sample(WeekReferenceFormat.Number)}");
        Add(WeekReferenceFormat.Label, Sample(WeekReferenceFormat.Label));
        Add(WeekReferenceFormat.LabelYear, Sample(WeekReferenceFormat.LabelYear));
        Add(WeekReferenceFormat.IsoCode, $"ISO   ·   {Sample(WeekReferenceFormat.IsoCode)}");
        Add(WeekReferenceFormat.Dates, strings["Dates"]);
        Add(WeekReferenceFormat.First, $"{strings["FirstDate"]}   ·   {Sample(WeekReferenceFormat.First)}");
        Add(WeekReferenceFormat.Last, $"{strings["LastDay"]}   ·   {Sample(WeekReferenceFormat.Last)}");
        Add(WeekReferenceFormat.Short, strings["CopyShort"]);
        Add(WeekReferenceFormat.Iso, strings["CopyIso"]);
    }
}
