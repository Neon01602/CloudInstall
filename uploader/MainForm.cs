using System.ComponentModel;

namespace CloudInstall.Uploader;

public sealed class MainForm : Form
{
    private readonly TextBox apiUrl = new() { Text = "http://13.50.241.205", Width = 260 };
    private readonly TextBox email = new() { PlaceholderText = "Email", Width = 190 };
    private readonly TextBox password = new() { PlaceholderText = "Password", UseSystemPasswordChar = true, Width = 150 };
    private readonly Button signIn = new() { Text = "Sign in", AutoSize = true };
    private readonly ComboBox packages = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, Enabled = false };
    private readonly Button chooseFolder = new() { Text = "Add folder to upload", AutoSize = true, Enabled = false };
    private readonly Button resume = new() { Text = "Start / resume queue", AutoSize = true, Enabled = false };
    private readonly Label status = new() { AutoSize = true, Text = "Sign in, choose a package, then add folders." };
    private readonly DataGridView grid = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AutoGenerateColumns = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect };
    private readonly NotifyIcon tray;
    private readonly UploadEngine engine = new();
    private readonly CancellationTokenSource shutdown = new();
    private readonly System.Windows.Forms.Timer refreshTimer = new() { Interval = 1000 };
    private bool exiting;

    public MainForm()
    {
        Text = "CloudInstall Background Uploader";
        Width = 920; Height = 560; MinimumSize = new Size(720, 420);
        StartPosition = FormStartPosition.CenterScreen;

        var top = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Padding = new Padding(10) };
        top.Controls.Add(new Label { Text = "Website", AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
        top.Controls.Add(apiUrl); top.Controls.Add(email); top.Controls.Add(password); top.Controls.Add(signIn);
        top.Controls.Add(new Label { Text = "Package", AutoSize = true, Margin = new Padding(12, 8, 3, 3) });
        top.Controls.Add(packages); top.Controls.Add(chooseFolder); top.Controls.Add(resume);

        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "File", DataPropertyName = "RelativePath", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Size", DataPropertyName = "SizeText", Width = 105 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Uploaded", DataPropertyName = "ProgressText", Width = 120 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Status", DataPropertyName = "Status", Width = 105 });

        var footer = new Panel { Dock = DockStyle.Fill, Height = 42, Padding = new Padding(10) };
        footer.Controls.Add(status);
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(8) };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(top, 0, 0); root.Controls.Add(grid, 0, 1); root.Controls.Add(footer, 0, 2);
        Controls.Add(root);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open CloudInstall Uploader", null, (_, _) => { Show(); WindowState = FormWindowState.Normal; Activate(); });
        menu.Items.Add("Exit", null, (_, _) => ExitApplication());
        tray = new NotifyIcon { Text = "CloudInstall uploads continue in the background", Icon = SystemIcons.Application, ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += (_, _) => { Show(); WindowState = FormWindowState.Normal; Activate(); };

        signIn.Click += async (_, _) => await SignInAsync();
        chooseFolder.Click += (_, _) => AddFolder();
        resume.Click += (_, _) => StartQueue();
        engine.Changed += RefreshGrid;
        refreshTimer.Tick += (_, _) => RefreshGrid();
        refreshTimer.Start();
        RefreshGrid();
        FormClosing += OnFormClosing;
    }

    private async Task SignInAsync()
    {
        signIn.Enabled = false;
        try
        {
            await engine.SignInAsync(apiUrl.Text.Trim(), email.Text.Trim(), password.Text);
            var items = await engine.GetPackagesAsync();
            packages.DataSource = new BindingList<PackageDto>(items);
            packages.Enabled = items.Count > 0;
            chooseFolder.Enabled = items.Count > 0;
            resume.Enabled = engine.Jobs.Count > 0;
            status.Text = $"Signed in. {items.Count} package(s) available; {engine.Jobs.Count} queued upload(s) saved.";
            password.Clear();
        }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { signIn.Enabled = true; }
    }

    private void AddFolder()
    {
        if (packages.SelectedItem is not PackageDto selected) { status.Text = "Select a package first."; return; }
        using var picker = new FolderBrowserDialog { Description = "Choose a folder to upload. The uploader reads it directly from its original location." };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            engine.AddFolder(selected.id, picker.SelectedPath);
            resume.Enabled = true;
            status.Text = "Folder added. The upload queue is saved locally and can resume after a network interruption.";
            RefreshGrid();
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }

    private void StartQueue()
    {
        if (!engine.IsSignedIn) { status.Text = "Sign in first. Saved uploads will resume after sign-in."; return; }
        resume.Enabled = false;
        _ = Task.Run(async () =>
        {
            try { await engine.RunQueueAsync(shutdown.Token); }
            catch (OperationCanceledException) { }
            finally
            {
                if (!IsDisposed && IsHandleCreated)
                    BeginInvoke(new Action(() => { resume.Enabled = engine.Jobs.Any(j => j.Status != "Completed"); RefreshGrid(); }));
            }
        });
        status.Text = "Upload worker is running. You can close this window; it will stay in the system tray.";
    }

    private void RefreshGrid()
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired) { BeginInvoke(RefreshGrid); return; }
        grid.DataSource = engine.Jobs.Select(j => new JobRow {
            RelativePath = j.RelativePath,
            SizeText = FormatBytes(j.SizeBytes),
            ProgressText = $"{FormatBytes(j.UploadedBytes)} / {FormatBytes(j.SizeBytes)}",
            Status = j.Status
        }).ToList();
        if (engine.Jobs.Count > 0 && engine.Jobs.All(j => j.Status == "Completed"))
            status.Text = "All queued uploads are complete.";
    }

    private static string FormatBytes(long bytes) =>
        bytes >= 1024L * 1024 * 1024 * 1024 ? $"{bytes / 1024d / 1024 / 1024 / 1024:0.00} TB" :
        bytes >= 1024L * 1024 * 1024 ? $"{bytes / 1024d / 1024 / 1024:0.00} GB" :
        bytes >= 1024L * 1024 ? $"{bytes / 1024d / 1024:0.0} MB" : $"{bytes:N0} B";

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            tray.ShowBalloonTip(1800, "CloudInstall is still running", "Uploads continue in the background. Open the tray icon to view them.", ToolTipIcon.Info);
        }
    }

    private void ExitApplication()
    {
        exiting = true;
        shutdown.Cancel();
        refreshTimer.Stop();
        tray.Visible = false;
        engine.Dispose();
        Application.Exit();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (!exiting) { shutdown.Cancel(); engine.Dispose(); }
            tray.Dispose(); refreshTimer.Dispose(); shutdown.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class JobRow
    {
        public string RelativePath { get; set; } = "";
        public string SizeText { get; set; } = "";
        public string ProgressText { get; set; } = "";
        public string Status { get; set; } = "";
    }
}