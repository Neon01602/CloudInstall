using System.Globalization;

namespace CloudInstall.Agent;

public sealed class MainForm : Form
{
    private readonly TextBox api = new() { Text = "https://your-cloudinstall-domain.example", Width = 430 };
    private readonly TextBox email = new() { PlaceholderText = "Email", Width = 220 };
    private readonly TextBox password = new() { PlaceholderText = "Password", UseSystemPasswordChar = true, Width = 180 };
    private readonly Button login = new() { Text = "Sign in", AutoSize = true };
    private readonly ListBox packages = new() { Dock = DockStyle.Fill };
    private readonly ListBox files = new() { Dock = DockStyle.Fill };
    private readonly TextBox offset = new() { Text = "0", Width = 130 };
    private readonly TextBox length = new() { Text = "1048576", Width = 130 };
    private readonly Button readRange = new() { Text = "Read range into cache", AutoSize = true, Enabled = false };
    private readonly Label status = new() { AutoSize = true, Text = "Sign in to load your cloud packages." };
    private readonly Label cacheInfo = new() { AutoSize = true, Text = $"Cache: {CacheLocation.Root}" };
    private CloudInstallClient? client;
    private CloudPackage? selectedPackage;
    private CloudFile? selectedFile;

    public MainForm()
    {
        Text = "CloudInstall Agent — Package Access";
        Width = 1050; Height = 700; MinimumSize = new Size(850, 560);
        StartPosition = FormStartPosition.CenterScreen;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 4 };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var auth = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        auth.Controls.Add(new Label { Text = "API URL", AutoSize = true, Margin = new Padding(3, 9, 3, 3) });
        auth.Controls.Add(api); auth.Controls.Add(email); auth.Controls.Add(password); auth.Controls.Add(login);

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, Size = new Size(950, 450), SplitterDistance = 390 };
        var left = new GroupBox { Text = "Your packages", Dock = DockStyle.Fill, Padding = new Padding(8) };
        left.Controls.Add(packages);
        var right = new GroupBox { Text = "Package files", Dock = DockStyle.Fill, Padding = new Padding(8) };
        right.Controls.Add(files);
        split.Panel1.Controls.Add(left); split.Panel2.Controls.Add(right);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Padding = new Padding(0, 8, 0, 0) };
        actions.Controls.Add(new Label { Text = "Byte offset", AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
        actions.Controls.Add(offset);
        actions.Controls.Add(new Label { Text = "Length (max 16 MiB)", AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
        actions.Controls.Add(length);
        actions.Controls.Add(readRange);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown };
        footer.Controls.Add(status); footer.Controls.Add(cacheInfo);
        root.Controls.Add(auth, 0, 0); root.Controls.Add(split, 0, 1); root.Controls.Add(actions, 0, 2); root.Controls.Add(footer, 0, 3);
        Controls.Add(root);

        login.Click += async (_, _) => await SignInAsync();
        packages.SelectedIndexChanged += async (_, _) => await LoadFilesAsync();
        files.SelectedIndexChanged += (_, _) => { selectedFile = files.SelectedItem as CloudFile; readRange.Enabled = selectedFile is not null; UpdateRangeDefaults(); };
        readRange.Click += async (_, _) => await ReadRangeAsync();
        FormClosed += (_, _) => client?.Dispose();
    }

    private async Task SignInAsync()
    {
        login.Enabled = false;
        try
        {
            client?.Dispose(); client = new CloudInstallClient();
            await client.SignInAsync(api.Text.Trim(), email.Text.Trim(), password.Text);
            var items = await client.GetPackagesAsync();
            packages.Items.Clear();
            foreach (var item in items) packages.Items.Add(item);
            status.Text = $"Signed in. Loaded {items.Count:N0} package(s).";
            password.Clear();
        }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { login.Enabled = true; }
    }

    private async Task LoadFilesAsync()
    {
        selectedPackage = packages.SelectedItem as CloudPackage;
        selectedFile = null; files.Items.Clear(); readRange.Enabled = false;
        if (selectedPackage is null || client is null) return;
        try
        {
            var items = await client.GetFilesAsync(selectedPackage.Id);
            foreach (var item in items) files.Items.Add(item);
            status.Text = $"'{selectedPackage.Name}': {items.Count:N0} file(s). Select a file to test range access.";
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }

    private void UpdateRangeDefaults()
    {
        if (selectedFile is null) return;
        offset.Text = "0";
        length.Text = Math.Min(selectedFile.SizeBytes, 1024 * 1024).ToString(CultureInfo.InvariantCulture);
    }

    private async Task ReadRangeAsync()
    {
        if (client is null || selectedPackage is null || selectedFile is null) return;
        if (!long.TryParse(offset.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var start) ||
            !int.TryParse(length.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var count))
        { status.Text = "Offset and length must be whole numbers."; return; }

        readRange.Enabled = false;
        try
        {
            var bytes = await client.ReadRangeAsync(selectedPackage.Id, selectedFile, start, count, CacheLocation.Root);
            status.Text = $"Read {bytes.Length:N0} bytes from '{selectedFile.RelativePath}'. Cached locally.";
        }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { readRange.Enabled = selectedFile is not null; }
    }
}
