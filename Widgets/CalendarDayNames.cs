using System;
using System.Collections.Generic;
using System.Text;
using Machitan.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Globalization.DateTimeFormatting;

namespace Machitan.Widgets;

/// <summary>
/// Keeps a CalendarView's day names (Sun, Mon, ...) on one line: its own template gives the
/// labels margins and a width that make "Mon" and "Wed" break in two (Sam's screenshot of the
/// Clock and calendar widget, 2026-11-26: "Mo / n", "We / d"). Once the calendar has laid
/// itself out, the seven labels are found and set to one line without margins; if one still
/// does not fit its column, they get a point smaller, down to 10. The same fix for the Clock
/// and calendar widget and the Win+N calendar (CalendarFlyout). Then it stops listening: it
/// waits on Loaded and SizeChanged, never on LayoutUpdated.
/// </summary>
internal sealed class CalendarDayNames
{
    /// <summary>The day names' format: three letters.</summary>
    internal const string Format = "{dayofweek.abbreviated(3)}";

    private const double SmallestFontSize = 10;

    /// <summary>Size changes to wait for the labels before giving up.</summary>
    private const int MostSearches = 30;

    /// <summary>Deferred fit checks to wait for valid layout slots before giving up.</summary>
    private const int MostDeferredChecks = 10;

    private readonly CalendarView _calendar;
    private readonly string _owner;
    private readonly List<TextBlock> _labels = new();
    private int _searches;
    private int _deferred;
    private bool _done;
    private bool _styled;

    private CalendarDayNames(CalendarView calendar, string owner)
    {
        _calendar = calendar;
        _owner = owner;
        _calendar.SizeChanged += OnSizeChanged;
        if (_calendar.IsLoaded)
        {
            TryFind();
        }
        else
        {
            _calendar.Loaded += OnLoaded;
        }
    }

    /// <summary>Starts looking after <paramref name="calendar"/> (it keeps the helper while it needs it).</summary>
    internal static void Fit(CalendarView calendar, string owner)
    {
        _ = new CalendarDayNames(calendar, owner);
    }

    private void Stop()
    {
        _done = true;
        _calendar.Loaded -= OnLoaded;
        _calendar.SizeChanged -= OnSizeChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _calendar.Loaded -= OnLoaded;
        TryFind();
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        TryFind();
    }

    /// <summary>Once the calendar has laid itself out: find its day-name labels and set them to one line.</summary>
    private void TryFind()
    {
        if (_done || _styled)
        {
            return;
        }

        try
        {
            if (_calendar.ActualWidth <= 0)
            {
                return;
            }

            FindLabels(_calendar, DayNames(_calendar.Language), _labels);
            if (_labels.Count == 0)
            {
                if (++_searches >= MostSearches)
                {
                    Stop();
                    var parts = new StringBuilder();
                    int lines = 0;
                    DescribeParts(_calendar, 0, parts, ref lines);
                    Log.Warn(_owner + ": the day-name labels were not found (language '" + _calendar.Language + "'). The calendar's parts:" + Environment.NewLine + parts);
                }

                return;
            }

            TextBlock first = _labels[0];
            string parent = VisualTreeHelper.GetParent(first) is FrameworkElement holder
                ? holder.GetType().Name + (holder.Name.Length > 0 ? " '" + holder.Name + "'" : string.Empty) + " " + Math.Round(holder.ActualWidth) + " wide"
                : "unknown";
            Log.Info(_owner + ": " + _labels.Count + " day-name labels found (first: '" + first.Text + "'"
                + (first.Name.Length > 0 ? ", named " + first.Name : string.Empty)
                + ", " + Math.Round(first.ActualWidth) + " wide, margin " + first.Margin.Left + "," + first.Margin.Top + "," + first.Margin.Right + "," + first.Margin.Bottom
                + ", font " + first.FontSize + ", in " + parent + ").");

            foreach (TextBlock label in _labels)
            {
                label.TextWrapping = TextWrapping.NoWrap;
                label.TextTrimming = TextTrimming.None;
                label.Margin = new Thickness(0);
                label.Padding = new Thickness(0);
                label.MinWidth = 0;
                label.MaxWidth = double.PositiveInfinity;
                label.Width = double.NaN;
                label.HorizontalAlignment = HorizontalAlignment.Center;
            }

            _styled = true;

            // Check the fit once this layout has run.
            CheckFit();
        }
        catch (Exception ex)
        {
            Stop();
            Log.Warn(_owner + ": the day names could not be adjusted.", ex);
        }
    }

    /// <summary>One label still too wide for its column: a point smaller, until all fit or the smallest size.</summary>
    private void CheckFit()
    {
        if (_done)
        {
            return;
        }

        try
        {
            bool slotsReady = true;
            bool tooNarrow = false;
            string widest = string.Empty;
            double widestNeeds = 0;
            double widestHas = 0;
            foreach (TextBlock label in _labels)
            {
                // The room is the label's column (its layout slot), not the centred label itself.
                double room = LayoutInformation.GetLayoutSlot(label).Width - label.Margin.Left - label.Margin.Right;
                if (room <= 0)
                {
                    slotsReady = false;
                    break;
                }

                double needs = NaturalWidth(label);
                if (needs > widestNeeds)
                {
                    widest = label.Text;
                    widestNeeds = needs;
                    widestHas = room;
                }

                if (needs > room + 0.5)
                {
                    tooNarrow = true;
                }
            }

            if (!slotsReady)
            {
                // The labels were styled before this layout finished; check again after it.
                if (++_deferred >= MostDeferredChecks)
                {
                    Stop();
                    Log.Warn(_owner + ": the day names could not be checked for fit; they may still break in two.");
                    return;
                }

                _calendar.DispatcherQueue.TryEnqueue(CheckFit);
                return;
            }

            double fontSize = _labels[0].FontSize;
            if (!tooNarrow || fontSize - 1 < SmallestFontSize)
            {
                Stop();
                Log.Info(_owner + ": day names " + (tooNarrow ? "still do not fit at the smallest size" : "fit")
                    + ", font " + fontSize + " (widest '" + widest + "' needs " + Math.Round(widestNeeds, 1) + ", has " + Math.Round(widestHas, 1) + ").");
                return;
            }

            foreach (TextBlock label in _labels)
            {
                label.FontSize = fontSize - 1;
            }

            // The smaller font lays out again; check the fit once it has.
            _calendar.DispatcherQueue.TryEnqueue(CheckFit);
        }
        catch (Exception ex)
        {
            Stop();
            Log.Warn(_owner + ": the day names could not be adjusted.", ex);
        }
    }

    /// <summary>The seven day names as the calendar shows them (same format, its own language).</summary>
    private static HashSet<string> DayNames(string language)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        DateTimeFormatter formatter = string.IsNullOrEmpty(language)
            ? new DateTimeFormatter(Format)
            : new DateTimeFormatter(Format, new[] { language });
        var day = new DateTimeOffset(2026, 1, 4, 12, 0, 0, TimeSpan.Zero);
        for (int i = 0; i < 7; i++)
        {
            names.Add(formatter.Format(day.AddDays(i)));
        }

        return names;
    }

    /// <summary>
    /// The day-name row: a panel holding exactly seven text labels side by side; failing that,
    /// labels whose text is a day name, or that the template names WeekDay1..7.
    /// </summary>
    private static void FindLabels(DependencyObject parent, HashSet<string> names, List<TextBlock> found)
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        var labels = new List<TextBlock>();
        for (int i = 0; i < count; i++)
        {
            if (VisualTreeHelper.GetChild(parent, i) is TextBlock label)
            {
                labels.Add(label);
            }
        }

        if (labels.Count == 7)
        {
            found.AddRange(labels);
            return;
        }

        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (IsCalendarItem(child))
            {
                // Day, month and year cells: numbers and month names, not day names.
                continue;
            }

            if (child is TextBlock text && (names.Contains(text.Text.Trim()) || text.Name.StartsWith("WeekDay", StringComparison.Ordinal)))
            {
                found.Add(text);
                continue;
            }

            FindLabels(child, names, found);
        }
    }

    private static bool IsCalendarItem(DependencyObject element)
    {
        string type = element.GetType().Name;
        return type.StartsWith("CalendarView", StringComparison.Ordinal) && type.EndsWith("Item", StringComparison.Ordinal);
    }

    /// <summary>One line per part (type, name, text), skipping the many day cells. For the log.</summary>
    private static void DescribeParts(DependencyObject parent, int depth, StringBuilder text, ref int lines)
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        int cells = 0;
        for (int i = 0; i < count && lines < 120; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (IsCalendarItem(child))
            {
                cells++;
                continue;
            }

            text.Append(' ', 2 * depth).Append(child.GetType().Name);
            if (child is FrameworkElement element)
            {
                if (element.Name.Length > 0)
                {
                    text.Append(" '").Append(element.Name).Append('\'');
                }

                text.Append(' ').Append(Math.Round(element.ActualWidth)).Append('x').Append(Math.Round(element.ActualHeight));
                if (element.Visibility != Visibility.Visible)
                {
                    text.Append(" hidden");
                }
            }

            if (child is TextBlock label)
            {
                text.Append(" text=\"").Append(label.Text).Append('"');
            }

            text.AppendLine();
            lines++;
            if (depth < 14)
            {
                DescribeParts(child, depth + 1, text, ref lines);
            }
        }

        if (cells > 0)
        {
            text.Append(' ', 2 * depth).Append('(').Append(cells).AppendLine(" calendar cells)");
            lines++;
        }
    }

    /// <summary>How wide the label's text is with unlimited room.</summary>
    private static double NaturalWidth(TextBlock label)
    {
        var probe = new TextBlock
        {
            Text = label.Text,
            FontSize = label.FontSize,
            FontFamily = label.FontFamily,
            FontWeight = label.FontWeight,
            FontStyle = label.FontStyle,
            FontStretch = label.FontStretch,
            CharacterSpacing = label.CharacterSpacing,
        };
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe.DesiredSize.Width;
    }
}
