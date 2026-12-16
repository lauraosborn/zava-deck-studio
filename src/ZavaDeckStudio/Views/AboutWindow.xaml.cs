using Microsoft.UI.Xaml;
using ZavaDeckStudio.Branding;
using ZavaDeckStudio.Services;

namespace ZavaDeckStudio.Views;

public sealed partial class AboutWindow : Window
{
    public AboutWindow(LocalAiRuntime runtime)
    {
        InitializeComponent();
        Title = $"About {BrandingConstants.AppName}";
        CompanyNameText.Text = BrandingConstants.CompanyName;
        AppNameText.Text = BrandingConstants.AppName;
        WatermarkText.Text = BrandingConstants.Watermark;
        DisclaimerText.Text = BrandingConstants.Disclaimer;
        VersionText.Text = $"Version {typeof(AboutWindow).Assembly.GetName().Version?.ToString(3) ?? "1.0.0"}";

        ModelLine.Text = $"{BrandingConstants.ModelInUseLabel} {runtime.ModelAlias} ({(runtime.ModelId.Length > 0 ? runtime.ModelId : "loading")})";
        LocalAiLine.Text = $"{BrandingConstants.LocalAiStatusLabel} {(runtime.IsLive ? $"running on this PC's {runtime.Device} via Foundry Local" : runtime.Status)}";
        NpuLine.Text = $"{BrandingConstants.NpuUtilisationLabel} {(runtime.Telemetry.NpuDetected ? $"{runtime.Telemetry.NpuName}, {runtime.Monitor.NpuPercent:F0}% now" : "no NPU on this PC; the GPU is used only with your approval")}";
        TokensLine.Text = $"{BrandingConstants.TokenProgressLabel} {runtime.SessionOutputTokens:N0} written this session · {runtime.LastTokensPerSecond:F1} tok/s last call";
        try
        {
            AppWindow.Resize(new Windows.Graphics.SizeInt32(720, 760));
            AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        }
        catch (Exception ex)
        {
            AppLog.Write($"About window: {ex.Message}");
        }
    }
}
