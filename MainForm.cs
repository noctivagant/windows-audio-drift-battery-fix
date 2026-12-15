using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HpDriverTest;

class MainForm : Form
{
    static readonly int[] TestMinutes = [1, 2, 4, 6, 10, 15, 30];
    static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(5);
    const double DriftThresholdMs = 20;
    const string IdleStatus = "Play a video on battery, select a test time, and click Start. The test itself is silent.";

    readonly ComboBox durationBox = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly Button startButton = new() { Text = "Start", AutoSize = true };
    readonly Button clearButton = new() { Text = "Clear results", AutoSize = true };
    readonly Label powerLabel = new() { AutoSize = true, Anchor = AnchorStyles.Left };
    readonly ProgressBar progressBar = new() { Dock = DockStyle.Top, Maximum = 1000 };
    readonly Label statusLabel = new() { Dock = DockStyle.Top, Text = IdleStatus };
    readonly ListView logView = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };
    readonly Label resultLabel = new() { Dock = DockStyle.Bottom };
    readonly System.Windows.Forms.Timer uiTimer = new() { Interval = 500 };
    readonly Stopwatch testWatch = new();

    CancellationTokenSource? cancel;
    TimeSpan testDuration;
    double? firstGapMs;
    double lastGapMs;

    public MainForm()
    {
        Text = "Audio gap test";
        ClientSize = new Size(Scaled(700), Scaled(520));
        StartPosition = FormStartPosition.CenterScreen;

        foreach (int minutes in TestMinutes)
            durationBox.Items.Add($"{minutes} min");
        durationBox.SelectedIndex = 2;
        durationBox.Width = Scaled(80);

        var topPanel = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(Scaled(6)) };
        topPanel.Controls.Add(new Label { Text = "Test time:", AutoSize = true, Anchor = AnchorStyles.Left });
        topPanel.Controls.Add(durationBox);
        topPanel.Controls.Add(startButton);
        topPanel.Controls.Add(clearButton);
        topPanel.Controls.Add(powerLabel);

        progressBar.Height = Scaled(18);
        statusLabel.Height = Scaled(28);
        statusLabel.Padding = new Padding(Scaled(6), Scaled(6), 0, 0);
        resultLabel.Height = Scaled(32);
        resultLabel.Padding = new Padding(Scaled(6), Scaled(6), 0, 0);
        resultLabel.Font = new Font(Font, FontStyle.Bold);

        logView.Columns.Add("Clock", Scaled(80));
        logView.Columns.Add("Elapsed", Scaled(70));
        logView.Columns.Add("Gap (ms)", Scaled(80), HorizontalAlignment.Right);
        logView.Columns.Add("Change (ms)", Scaled(90), HorizontalAlignment.Right);
        logView.Columns.Add("Power", Scaled(340));

        // Docking runs from the last control added to the first.
        Controls.Add(logView);
        Controls.Add(resultLabel);
        Controls.Add(statusLabel);
        Controls.Add(progressBar);
        Controls.Add(topPanel);

        startButton.Click += OnStartClick;
        clearButton.Click += OnClearClick;
        uiTimer.Tick += (_, _) => UpdateStatus();
        uiTimer.Start();
        UpdateStatus();
    }

    int Scaled(int pixels) => pixels * DeviceDpi / 96;

    async void OnStartClick(object? sender, EventArgs e)
    {
        // While a test runs, the button stops it.
        if (cancel != null)
        {
            cancel.Cancel();
            return;
        }

        testDuration = TimeSpan.FromMinutes(TestMinutes[durationBox.SelectedIndex]);
        firstGapMs = null;
        cancel = new CancellationTokenSource();
        CancellationToken token = cancel.Token;

        startButton.Text = "Stop";
        durationBox.Enabled = false;
        resultLabel.Text = "";
        AddLogRow($"Start, {durationBox.Text}", "", "", PowerText());
        testWatch.Restart();

        try
        {
            await Task.Run(() => AudioGapTest.Run(testDuration, SampleInterval, PostSample, token));
            ShowResult(token.IsCancellationRequested);
        }
        catch (Exception ex)
        {
            resultLabel.ForeColor = Color.Firebrick;
            resultLabel.Text = "Test failed: " + ex.Message;
        }

        testWatch.Stop();
        cancel.Dispose();
        cancel = null;
        startButton.Text = "Start";
        durationBox.Enabled = true;
    }

    void OnClearClick(object? sender, EventArgs e)
    {
        logView.Items.Clear();
        resultLabel.Text = "";

        // A running test keeps its progress and keeps logging.
        if (cancel == null)
        {
            progressBar.Value = 0;
            statusLabel.Text = IdleStatus;
        }
    }

    // Called on the measuring thread.
    void PostSample(GapSample sample)
    {
        if (IsHandleCreated)
            BeginInvoke(() => OnSample(sample));
    }

    void OnSample(GapSample sample)
    {
        firstGapMs ??= sample.GapMs;
        lastGapMs = sample.GapMs;
        AddLogRow(sample.Elapsed.ToString(@"mm\:ss"), sample.GapMs.ToString("0"), ChangeText(), PowerText());
    }

    void AddLogRow(string elapsed, string gap, string change, string power)
    {
        var row = new ListViewItem([DateTime.Now.ToString("HH:mm:ss"), elapsed, gap, change, power]);
        logView.Items.Add(row);
        row.EnsureVisible();
    }

    void ShowResult(bool stopped)
    {
        progressBar.Value = stopped ? progressBar.Value : progressBar.Maximum;

        if (firstGapMs == null)
        {
            resultLabel.ForeColor = ForeColor;
            resultLabel.Text = "Stopped before the first measurement.";
            return;
        }

        bool drift = lastGapMs - firstGapMs.Value >= DriftThresholdMs;
        string elapsed = testWatch.Elapsed.ToString(@"mm\:ss");
        resultLabel.ForeColor = drift ? Color.Firebrick : Color.ForestGreen;
        resultLabel.Text = drift
            ? $"Drift detected: the gap grew by {ChangeText()} ms in {elapsed}. Sound will run ahead of the picture."
            : $"Stable: the gap changed by {ChangeText()} ms in {elapsed}.";
        AddLogRow(stopped ? "Stopped" : "Done", "", ChangeText(), PowerText());
    }

    void UpdateStatus()
    {
        powerLabel.Text = "Power: " + PowerText();

        if (cancel == null)
            return;

        TimeSpan elapsed = testWatch.Elapsed < testDuration ? testWatch.Elapsed : testDuration;
        progressBar.Value = (int)(elapsed.TotalSeconds / testDuration.TotalSeconds * progressBar.Maximum);

        string progress = $"{elapsed:mm\\:ss} of {testDuration:mm\\:ss}";
        statusLabel.Text = firstGapMs == null
            ? $"{progress}. Measuring..."
            : $"{progress}. Gap now {lastGapMs:0} ms, at start {firstGapMs:0} ms, change {ChangeText()} ms.";
    }

    string ChangeText() => (lastGapMs - firstGapMs.GetValueOrDefault()).ToString("+0;-0;0");

    static string PowerText()
    {
        string source = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online ? "Charger" : "Battery";
        return $"{source}, {PowerModeName()}";
    }

    static string PowerModeName()
    {
        if (PowerGetEffectiveOverlayScheme(out Guid mode) != 0)
            return "unknown power mode";

        return mode.ToString() switch
        {
            "961cc777-2547-4f9d-8174-7d86181b8a7a" => "Best power efficiency",
            "00000000-0000-0000-0000-000000000000" => "Balanced",
            "ded574b5-45a0-4f42-8737-46345c09c238" => "Best performance",
            var other => other
        };
    }

    [DllImport("powrprof.dll")]
    static extern uint PowerGetEffectiveOverlayScheme(out Guid scheme);

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        cancel?.Cancel();
        base.OnFormClosing(e);
    }
}
