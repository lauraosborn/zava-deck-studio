namespace ZavaDeckStudio.Core.Pptx;

public enum TemplateMotif
{
    Midnight,
    Daylight,
    Horizon,
    Grove
}

/// <summary>Design tokens for one of the pre-loaded Zava PowerPoint templates.</summary>
public sealed record ZavaTemplateSpec
{
    public required string Name { get; init; }
    public required string FileName { get; init; }
    public required TemplateMotif Motif { get; init; }
    public required string Tagline { get; init; }
    public required string Description { get; init; }
    public required string BestFor { get; init; }

    // Theme colour scheme
    public required string Dk1 { get; init; }
    public required string Lt1 { get; init; }
    public required string Dk2 { get; init; }
    public required string Lt2 { get; init; }
    public required string[] Accents { get; init; }

    public required string MajorFont { get; init; }
    public required string MinorFont { get; init; }

    /// <summary>True when ordinary content slides are dark (text maps to lt1).</summary>
    public required bool DarkContent { get; init; }

    /// <summary>Background of ordinary content slides.</summary>
    public required string ContentBackground { get; init; }

    /// <summary>Background of bookend slides (title, section, closing).</summary>
    public required string FeatureBackground { get; init; }

    /// <summary>Optional second colour for a gradient feature background.</summary>
    public string? FeatureBackground2 { get; init; }

    /// <summary>Scheme colour used to fill cards and panels on content slides.</summary>
    public required string CardFill { get; init; }

    public required int TitleSize { get; init; }
    public required int HeroTitleSize { get; init; }
    public bool HeroTitleItalic { get; init; }
    public bool StatementItalic { get; init; }
    public string StatementFont { get; init; } = "+mj-lt";
    public string NumberFont { get; init; } = "+mj-lt";
    public string BulletChar { get; init; } = "•";

    public static IReadOnlyList<ZavaTemplateSpec> All { get; } = new[]
    {
        new ZavaTemplateSpec
        {
            Name = "Zava Midnight",
            FileName = "Zava Midnight.pptx",
            Motif = TemplateMotif.Midnight,
            Tagline = "Executive dark theme with a teal glow",
            Description = "A premium dark theme for leadership briefings and keynote moments. Deep ink backgrounds, a teal-green glow and confident Segoe UI typography.",
            BestFor = "Executive briefings, keynotes, vision decks",
            Dk1 = "0B0F14", Lt1 = "FFFFFF", Dk2 = "161C25", Lt2 = "9AA6B5",
            Accents = new[] { "3FCAA9", "5C8CD2", "B3E164", "F8EA70", "29B1B6", "F0783C" },
            MajorFont = "Segoe UI Semibold", MinorFont = "Segoe UI",
            DarkContent = true,
            ContentBackground = "0B0F14", FeatureBackground = "070A0E",
            CardFill = "bg2",
            TitleSize = 3200, HeroTitleSize = 5400,
            StatementFont = "Segoe UI Light",
        },
        new ZavaTemplateSpec
        {
            Name = "Zava Daylight",
            FileName = "Zava Daylight.pptx",
            Motif = TemplateMotif.Daylight,
            Tagline = "Warm, editorial light theme in coral",
            Description = "A bright editorial theme for customer conversations. Warm paper backgrounds, Georgia headlines and a coral accent that feels human and approachable.",
            BestFor = "Customer meetings, workshops, proposals",
            Dk1 = "1F2328", Lt1 = "FFFFFF", Dk2 = "5B6068", Lt2 = "F6EFE6",
            Accents = new[] { "E8673A", "1F8A8F", "F2B84B", "6C8EBF", "B6452C", "7FA36B" },
            MajorFont = "Georgia", MinorFont = "Segoe UI",
            DarkContent = false,
            ContentBackground = "FAF7F2", FeatureBackground = "E8673A",
            CardFill = "bg1",
            TitleSize = 3200, HeroTitleSize = 4800,
            StatementItalic = true,
            NumberFont = "Segoe UI Light",
        },
        new ZavaTemplateSpec
        {
            Name = "Zava Horizon",
            FileName = "Zava Horizon.pptx",
            Motif = TemplateMotif.Horizon,
            Tagline = "Bold blue gradients with a bright yellow accent",
            Description = "A high-energy theme for launches and campaigns. Sweeping navy-to-blue gradients, horizon arcs and a sunny yellow accent on crisp white content slides.",
            BestFor = "Launches, partner events, sales kick-offs",
            Dk1 = "0F1B3D", Lt1 = "FFFFFF", Dk2 = "56627E", Lt2 = "EEF2FB",
            Accents = new[] { "3A5BD9", "F8C933", "22B8DE", "FF6B8B", "7C5CFF", "2ECC9A" },
            MajorFont = "Segoe UI Black", MinorFont = "Segoe UI",
            DarkContent = false,
            ContentBackground = "FFFFFF", FeatureBackground = "0F1B3D", FeatureBackground2 = "3A5BD9",
            CardFill = "bg2",
            TitleSize = 3000, HeroTitleSize = 5000,
            StatementFont = "Segoe UI Semibold",
        },
        new ZavaTemplateSpec
        {
            Name = "Zava Grove",
            FileName = "Zava Grove.pptx",
            Motif = TemplateMotif.Grove,
            Tagline = "Natural greens and organic shapes",
            Description = "A calm, natural theme for sustainability and people stories. Deep forest greens, soft cream backgrounds, lime highlights and organic rounded shapes.",
            BestFor = "Sustainability, culture, community, education",
            Dk1 = "12372A", Lt1 = "FFFFFF", Dk2 = "5E6F64", Lt2 = "F4F1E6",
            Accents = new[] { "3F8F4E", "B3D964", "E0A458", "5FA7B0", "D96C4F", "A9B89A" },
            MajorFont = "Bahnschrift SemiBold", MinorFont = "Segoe UI",
            DarkContent = false,
            ContentBackground = "F4F1E6", FeatureBackground = "12372A",
            CardFill = "bg1",
            TitleSize = 3200, HeroTitleSize = 5200,
            StatementFont = "Bahnschrift Light",
            BulletChar = "■",
        },
    };
}
