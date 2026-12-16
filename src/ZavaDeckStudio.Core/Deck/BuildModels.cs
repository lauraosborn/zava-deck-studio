namespace ZavaDeckStudio.Core.Deck;

public enum StepState
{
    Pending,
    Running,
    Done,
    Warning,
    Failed
}

/// <summary>What the model is doing within a slide step.</summary>
public enum BuildPhase
{
    Writing,
    Reformatting,
    WritingNotes
}

/// <summary>One line of the on-screen activity feed.</summary>
public sealed class BuildStep
{
    public string Id { get; init; } = "";
    public string Title { get; set; } = "";

    /// <summary>The slide's title on its own (no "Slide 3:" prefix). Stays the same while the slide is written.</summary>
    public string SlideTitle { get; set; } = "";

    public BuildPhase Phase { get; set; }
    public string Detail { get; set; } = "";
    public StepState State { get; set; } = StepState.Pending;
    public bool IsInference { get; init; }
    public int SlideIndex { get; init; } = -1;
    public int ExpectedTokens { get; set; }
    public int Tokens { get; set; }
    public double Seconds { get; set; }
    public double TokensPerSecond { get; set; }
    public bool IsReplay { get; set; }
}

/// <summary>Running totals for the Local AI summary and the header bar.</summary>
public sealed class BuildStats
{
    public int InferenceCalls { get; set; }
    public int ReplayCalls { get; set; }
    public int Retries { get; set; }
    public int FallbackSlides { get; set; }
    public int PromptTokens { get; set; }
    public bool PromptTokensEstimated { get; set; } = true;
    public int OutputTokens { get; set; }
    public double GenerationSeconds { get; set; }
    public double FirstTokenMsTotal { get; set; }
    public int FirstTokenSamples { get; set; }
    public TimeSpan Elapsed { get; set; }
    public long BytesSentToCloud => 0;

    public double TokensPerSecond => GenerationSeconds > 0.05 ? OutputTokens / GenerationSeconds : 0;
    public double AverageFirstTokenMs => FirstTokenSamples > 0 ? FirstTokenMsTotal / FirstTokenSamples : 0;
    public int TotalTokens => PromptTokens + OutputTokens;

    public BuildStats Snapshot() => (BuildStats)MemberwiseClone();
}

/// <summary>A progress notification raised while a deck is being built.</summary>
public sealed record BuildUpdate(
    string Message,
    BuildStep? Step,
    double Progress,
    TimeSpan? Remaining,
    int SlideIndex,
    SlideContent? Slide,
    BuildStats Stats,
    bool StepsChanged = false);

public sealed class DeckBuildResult
{
    public DeckPlan Plan { get; init; } = new();
    public string OutputPath { get; init; } = "";
    public BuildStats Stats { get; init; } = new();
    public List<BuildStep> Steps { get; init; } = new();
    public EngineDescriptor Engine { get; init; } = new();
    public string TemplateName { get; init; } = "";
    public TimeSpan Duration { get; init; }
}
