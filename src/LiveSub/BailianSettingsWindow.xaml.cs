using System.Windows;
using LiveSub.Services;

namespace LiveSub;

public partial class BailianSettingsWindow : Window
{
    private readonly OverlayWindow _overlay;
    public BailianSettingsWindow(OverlayWindow overlay)
    {
        InitializeComponent();
        _overlay = overlay;
        Region.SelectedIndex = overlay.BailianRegion == "ap-southeast-1" ? 1 : 0;
        Workspace.Text = overlay.BailianWorkspace;
        try { Feedback.Text = BailianCredentials.Read() == null ? "尚未保存密钥" : "密钥已保存到 Windows 凭据管理器"; }
        catch { Feedback.Text = "无法访问 Windows 凭据管理器"; }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var region = Region.SelectedIndex == 1 ? "ap-southeast-1" : "cn-beijing";
        var workspace = Workspace.Text.Trim();
        try
        {
            BailianSession.Endpoint(workspace, region);
            // 留空时保留已有凭据，只有明确输入才替换。
            if (Key.Password.Trim() is { Length: > 0 } key) BailianCredentials.Save(key);
            _overlay.SaveBailian(region, workspace);
            Key.Clear();
            DialogResult = true;
        }
        catch (Exception ex) { Feedback.Text = ex.Message; }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        try { BailianCredentials.Clear(); Key.Clear(); Feedback.Text = "密钥已清除"; }
        catch { Feedback.Text = "无法清除 Windows 凭据"; }
    }
}
