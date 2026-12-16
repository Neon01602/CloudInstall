using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace CloudInstall.Agent;

public sealed class MainForm : Form
{
    private readonly TextBox api = new() { Text = "https://your-cloudinstall-domain.example", Width = 360 };
    private readonly TextBox email = new() { PlaceholderText = "Email", Width = 360 };
    private readonly TextBox password = new() { PlaceholderText = "Password", UseSystemPasswordChar = true, Width = 360 };
    private readonly Button login = new() { Text = "Sign in", AutoSize = true };
    private readonly Label status = new() { AutoSize = true, Text = "Connect to your CloudInstall server." };

    public MainForm()
    {
        Text = "CloudInstall Agent";
        Width = 520; Height = 330; StartPosition = FormStartPosition.CenterScreen;
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, Padding = new Padding(24), WrapContents = false };
        panel.Controls.Add(new Label { Text = "CloudInstall Agent", AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
        panel.Controls.Add(new Label { Text = "API URL", AutoSize = true }); panel.Controls.Add(api);
        panel.Controls.Add(email); panel.Controls.Add(password); panel.Controls.Add(login); panel.Controls.Add(status);
        Controls.Add(panel);
        login.Click += async (_, _) => await SignInAsync();
    }

    private async Task SignInAsync()
    {
        login.Enabled = false;
        try
        {
            using var http = new HttpClient();
            var body = JsonSerializer.Serialize(new { email = email.Text.Trim(), password = password.Text });
            using var response = await http.PostAsync(api.Text.TrimEnd('/') + "/api/auth/login",
                new StringContent(body, Encoding.UTF8, "application/json"));
            var json = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Sign-in failed. Check the server URL and credentials.");
            using var doc = JsonDocument.Parse(json);
            var token = doc.RootElement.GetProperty("token").GetString();
            status.Text = "Signed in successfully. Virtual-drive mounting is not yet implemented in this initial build.";
            MessageBox.Show("Your account is connected. This preview agent does not yet mount cloud packages as a Windows drive.", "CloudInstall Agent", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { login.Enabled = true; }
    }
}
