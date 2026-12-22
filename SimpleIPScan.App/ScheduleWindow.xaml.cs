using System.Windows;
using System.Windows.Controls;
using SimpleIPScan.Core.Scheduling;

namespace SimpleIPScan.App;

public partial class ScheduleWindow : Window
{
    private sealed record Interval(int Minutes, string Text);

    private readonly ScanScheduler _scheduler;

    public ScheduleWindow(ScanScheduler scheduler, string startAddress, string endAddress)
    {
        InitializeComponent();
        _scheduler = scheduler;

        var current = scheduler.Schedule?.IntervalMinutes ?? 0;
        var minutes = new[] { 15, 30, 60, 240, 1440 }.Append(current).Where(value => value > 0).Distinct().Order();
        var intervals = new List<Interval> { new(0, "only when I press Scan") };
        intervals.AddRange(minutes.Select(value => new Interval(value, ScanScheduler.Describe(value))));

        RangeText.Text = $"This scans {startAddress} to {endAddress}, but only while this computer is on the network it is on now.";
        StartBox.IsChecked = StartWithWindows.IsEnabled;
        IntervalPicker.ItemsSource = intervals;
        IntervalPicker.SelectedItem = intervals.Find(interval => interval.Minutes == current);
    }

    private int SelectedMinutes => (IntervalPicker.SelectedItem as Interval)?.Minutes ?? 0;

    private void IntervalPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Starting with Windows is only useful for scans that run by themselves.
        var enabled = SelectedMinutes > 0;
        StartBox.IsEnabled = enabled;
        Explanation.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        SaveButton.IsEnabled = false;
        var minutes = SelectedMinutes;
        var error = minutes > 0 ? await _scheduler.EnableAsync(minutes) : _scheduler.Disable();

        var start = minutes > 0 && StartBox.IsChecked == true;
        if (error is null && start != StartWithWindows.IsEnabled)
        {
            error = StartWithWindows.Set(start);
        }

        SaveButton.IsEnabled = true;
        if (error is null)
        {
            Close();
            return;
        }

        ErrorText.Text = error;
        ErrorText.Visibility = Visibility.Visible;
    }
}
