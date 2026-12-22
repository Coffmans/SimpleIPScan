using System.Collections.Concurrent;
using System.Net;
using SimpleIPScan.Core;
using SimpleIPScan.Properties;

namespace SimpleIPScan
{
    public partial class Form1 : Form
    {
        private readonly ImageList _imageList = new ImageList();

        // Filled by the scan's threads and emptied by the timer on the UI thread.
        private readonly ConcurrentQueue<ScanResult> _pendingResults = new();

        // Every result so far, and the ones on display, both in address order.
        private readonly SortedList<uint, ScanResult> _results = new();
        private readonly List<uint> _displayedKeys = new();

        private CancellationTokenSource? _scanCancellation;

        public Form1()
        {
            InitializeComponent();
        }

        private void Form1_Load(object sender, EventArgs e)
        {
            _imageList.Images.Add("error", Resources.error);
            _imageList.Images.Add("success", Resources.success);
            _imageList.Images.Add("maybe", Resources.maybe);
            lvIPAddresses.SmallImageList = _imageList;

            if (LocalNetwork.FindPrimary(LocalNetwork.GetSubnets()) is { } subnet)
            {
                var (start, end) = subnet.SuggestedRange();
                maskedStartIP.Text = start.ToString();
                maskedEndIP.Text = end.ToString();
            }
        }

        private async void btnScan_Click(object sender, EventArgs e)
        {
            if (_scanCancellation != null)
            {
                btnScan.Enabled = false;
                lblStatus.Text = "Cancelling...";
                _scanCancellation.Cancel();
                return;
            }

            if (!IpRange.TryCreate(maskedStartIP.Text, maskedEndIP.Text, out var range, out var error))
            {
                MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using var cancellation = new CancellationTokenSource();
            _scanCancellation = cancellation;
            ShowScanning(true);

            _pendingResults.Clear();
            _results.Clear();
            RefreshList();
            progressBar1.Value = 0;
            progressBar1.Maximum = range.Count;
            lblStatus.Text = $"Scanning {range.Count:N0} addresses...";
            resultsTimer.Start();

            ScanSummary? summary = null;
            try
            {
                // Task.Run keeps the scan's setup work from freezing the window.
                summary = await Task.Run(() =>
                    NetworkScanner.CreateDefault().ScanAsync(range, _pendingResults.Enqueue, cancellation.Token));
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    lblStatus.Text = "The scan stopped because of an error.";
                    MessageBox.Show(this, $"The scan could not be completed.\n\n{ex.Message}", Text,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                _scanCancellation = null;
            }

            // The window may have been closed during the scan.
            if (IsDisposed)
            {
                return;
            }

            resultsTimer.Stop();
            ShowPendingResults();
            ShowScanning(false);

            if (summary != null)
            {
                ShowSummary(range, summary);
            }
        }

        private void ShowSummary(IpRange range, ScanSummary summary)
        {
            var status = summary.Cancelled
                ? $"Scan cancelled after {summary.Scanned:N0} of {range.Count:N0} addresses. Devices found: {summary.Online:N0}"
                : $"Scan complete. Devices found: {summary.Online:N0}";
            if (summary.NameLookupFailures > 0)
            {
                status += $" ({summary.NameLookupFailures:N0} host name lookups failed)";
            }

            lblStatus.Text = status;

            if (!summary.Cancelled)
            {
                using var results = new ResultsWindow(range.Start.ToString(), range.End.ToString(), summary);
                results.ShowDialog(this);
            }
        }

        private void ShowScanning(bool scanning)
        {
            btnScan.Text = scanning ? "Cancel" : "Scan";
            btnScan.Enabled = true;
            maskedStartIP.Enabled = !scanning;
            maskedEndIP.Enabled = !scanning;
        }

        private void resultsTimer_Tick(object sender, EventArgs e) => ShowPendingResults();

        private void ShowPendingResults()
        {
            if (_pendingResults.IsEmpty)
            {
                return;
            }

            lvIPAddresses.BeginUpdate();
            try
            {
                while (_pendingResults.TryDequeue(out var result))
                {
                    var key = SortKey(result.Address);
                    _results[key] = result;

                    if (IsVisible(result))
                    {
                        // Results arrive out of order, so insert each one in its place.
                        var index = ~_displayedKeys.BinarySearch(key);
                        _displayedKeys.Insert(index, key);
                        lvIPAddresses.Items.Insert(index, CreateItem(result));
                    }
                }
            }
            finally
            {
                lvIPAddresses.EndUpdate();
            }

            progressBar1.Value = Math.Min(_results.Count, progressBar1.Maximum);
        }

        private void chkHideUnused_CheckedChanged(object sender, EventArgs e) => RefreshList();

        private void RefreshList()
        {
            var visible = _results.Where(entry => IsVisible(entry.Value)).ToList();

            _displayedKeys.Clear();
            _displayedKeys.AddRange(visible.Select(entry => entry.Key));

            lvIPAddresses.BeginUpdate();
            lvIPAddresses.Items.Clear();
            lvIPAddresses.Items.AddRange(visible.Select(entry => CreateItem(entry.Value)).ToArray());
            lvIPAddresses.EndUpdate();
        }

        private bool IsVisible(ScanResult result) =>
            !chkHideUnused.Checked || result.Status != HostStatus.NotFound;

        private static uint SortKey(IPAddress address)
        {
            var bytes = address.GetAddressBytes();
            return (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]);
        }

        private static ListViewItem CreateItem(ScanResult result)
        {
            var (image, status) = result.Status switch
            {
                HostStatus.Online => ("success", "Online"),
                HostStatus.NameOnly => ("maybe", "Offline, name in DNS"),
                _ => ("error", "Not found"),
            };

            var ping = result.PingTime is { } time
                ? time.TotalMilliseconds < 1 ? "< 1 ms" : $"{time.TotalMilliseconds:0} ms"
                : result.Status == HostStatus.Online ? "No reply" : "";

            return new ListViewItem(
                [
                    result.Address.ToString(),
                    status,
                    result.HostName ?? (result.NameLookupFailed ? "(lookup failed)" : ""),
                    ping,
                    result.MacAddress is { } mac ? MacVendors.Format(mac) : "",
                    result.Manufacturer ?? "",
                ],
                image);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _scanCancellation?.Cancel();
            base.OnFormClosed(e);
        }
    }
}
