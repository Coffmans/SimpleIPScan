using SimpleIPScan.Core;

namespace SimpleIPScan
{
    public partial class ResultsWindow : Form
    {
        private readonly string _startingIp;
        private readonly string _endingIp;
        private readonly ScanSummary _summary;

        public ResultsWindow(string startingIp, string endingIp, ScanSummary summary)
        {
            InitializeComponent();

            _startingIp = startingIp;
            _endingIp = endingIp;
            _summary = summary;
        }

        private void ResultsWindow_Load(object sender, EventArgs e)
        {
            txtIPRange.Text = _startingIp + " - " + _endingIp;
            txtTotalNumber.Text = _summary.Scanned.ToString("N0");
            txtTotalReachable.Text = _summary.Online.ToString("N0");
            txtTotalUnreachable.Text = (_summary.Scanned - _summary.Online).ToString("N0");
            txtTotalTime.Text = _summary.Elapsed.TotalSeconds.ToString("N1") + " secs";
        }
    }
}
