namespace ZavaDeckStudio.Core.Deck;

public enum Audience
{
    Internal,
    External
}

public enum DetailLevel
{
    Light,
    Balanced,
    Detailed
}

public enum NotesStyle
{
    TalkingPoints,
    FullScript
}

/// <summary>What the presenter asked for: topic, brief, options and the PowerPoint template to build with.</summary>
public sealed record DeckRequest
{
    public const int MinSlides = 5;
    public const int MaxSlides = 15;

    public string Topic { get; init; } = "";
    public string Brief { get; init; } = "";
    public int SlideCount { get; init; } = 10;
    public Audience Audience { get; init; } = Audience.External;
    public DetailLevel Detail { get; init; } = DetailLevel.Balanced;
    public NotesStyle Notes { get; init; } = NotesStyle.TalkingPoints;

    /// <summary>Adds a final appendix slide that explains how Local AI built the deck.</summary>
    public bool IncludeLocalAiAppendix { get; init; } = true;

    public string TemplatePath { get; init; } = "";

    public int ClampedSlideCount => Math.Clamp(SlideCount, MinSlides, MaxSlides);

    public string AudienceLabel => Audience == Audience.External ? "External" : "Internal";
}

public enum SlideKind
{
    Title,
    Agenda,
    Section,
    Bullets,
    TwoColumn,
    KeyStat,
    ThreeCards,
    Process,
    Statement,
    Closing,
    LocalAiSummary
}

public sealed record CardItem(string Heading, string Text);

/// <summary>The content of one slide, filled in by the on-device model (or composed deterministically).</summary>
public sealed class SlideContent
{
    public SlideKind Kind { get; set; }
    public string Role { get; set; } = "";
    public string Guidance { get; set; } = "";
    public int Group { get; set; }

    public string Title { get; set; } = "";
    public string KeyMessage { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string Eyebrow { get; set; } = "";
    public List<string> Bullets { get; set; } = new();

    public string LeftHeading { get; set; } = "";
    public List<string> LeftBullets { get; set; } = new();
    public string RightHeading { get; set; } = "";
    public List<string> RightBullets { get; set; } = new();

    public string Stat { get; set; } = "";
    public string StatLabel { get; set; } = "";

    public List<CardItem> Cards { get; set; } = new();

    public string Statement { get; set; } = "";
    public string Attribution { get; set; } = "";
    public string Message { get; set; } = "";

    public string Notes { get; set; } = "";

    /// <summary>Metric tiles for the Local AI appendix slide.</summary>
    public List<CardItem> Metrics { get; set; } = new();

    /// <summary>True when the model output could not be used and the slide was composed from the outline.</summary>
    public bool IsFallback { get; set; }

    /// <summary>True when this slide's text came from the labelled replay safety net, not live inference.</summary>
    public bool IsReplay { get; set; }

    public bool NeedsModel => Kind is not (SlideKind.Title or SlideKind.Agenda or SlideKind.Section or SlideKind.LocalAiSummary);

    public SlideContent Clone()
    {
        var copy = (SlideContent)MemberwiseClone();
        copy.Bullets = new List<string>(Bullets);
        copy.LeftBullets = new List<string>(LeftBullets);
        copy.RightBullets = new List<string>(RightBullets);
        copy.Cards = new List<CardItem>(Cards);
        copy.Metrics = new List<CardItem>(Metrics);
        return copy;
    }
}

public sealed class DeckPlan
{
    public DeckRequest Request { get; set; } = new();
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public List<string> Parts { get; set; } = new();
    public List<SlideContent> Slides { get; set; } = new();
}

/// <summary>Describes the on-device engine so the deck and UI can say exactly where inference ran.</summary>
public sealed record EngineDescriptor
{
    public string Runtime { get; init; } = "Foundry Local";
    public string ModelAlias { get; init; } = "";
    public string ModelId { get; init; } = "";
    public string Device { get; init; } = "";
    public string Accelerator { get; init; } = "";
    public string ExecutionProvider { get; init; } = "";
    public bool IsReplay { get; init; }
}
