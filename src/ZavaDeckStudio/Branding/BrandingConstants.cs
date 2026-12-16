namespace ZavaDeckStudio.Branding;

/// <summary>
/// Surface AI Factory, Section 1.1 Brand Consistency. Single source of truth for Zava branding and the
/// Surface AI Factory watermark. Every surface that shows product identity reads from here.
/// </summary>
public static class BrandingConstants
{
    public const string CompanyName = "Zava";
    public const string AppName = "Zava Deck Studio";
    public const string Tagline = "Offline PowerPoint decks, written by Local AI on this PC";
    public const string LogoAssetPath = "ms-appx:///Assets/zava-logo.png";

    /// <summary>The exact watermark text. Do not reword, abbreviate or localise.</summary>
    public const string Watermark = "Built by Surface AI Factory";

    public const string Attribution = "Built by Surface AI Factory, a Microsoft Surface engineering prototype for Zava.";

    public const string Disclaimer =
        "This application is a prototype created for demonstration purposes. It is not intended for production use and carries no warranty, support or service-level commitment. "
        + "AI-generated content may be inaccurate: review every claim and figure before presenting. Zava and the customers in the samples are fictitious.";

    // AI transparency, Section 1.2
    public const string ModelInUseLabel = "Model:";
    public const string LocalAiStatusLabel = "Local AI:";
    public const string NpuUtilisationLabel = "NPU:";
    public const string GpuUtilisationLabel = "GPU:";
    public const string TokenProgressLabel = "Tokens:";

    /// <param name="processor">"NPU" or "GPU": the processor running the model, so the line never shows an idle NPU.</param>
    public static string FormatTransparencyLine(string modelName, string localAiStatus, string processor, double utilisationPercent, double tokensPerSecond) =>
        string.Format("{0} {1}  |  {2} {3}  |  {4} {5:F0}%  |  {6} {7:F1} tok/s",
            ModelInUseLabel, string.IsNullOrEmpty(modelName) ? "loading" : modelName,
            LocalAiStatusLabel, localAiStatus,
            processor == "NPU" ? NpuUtilisationLabel : GpuUtilisationLabel, utilisationPercent,
            TokenProgressLabel, tokensPerSecond);
}
