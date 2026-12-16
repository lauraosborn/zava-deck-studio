namespace ZavaDeckStudio.Core.Deck;

/// <summary>
/// Decides the shape of the deck before any inference runs: which slide types appear, in which order,
/// and what each content slide is for. A fixed storyline keeps small on-device models on track and
/// gives every deck length a complete narrative (context, approach, next steps).
/// </summary>
public static class DeckStructure
{
    private sealed record ArcRole(SlideKind Kind, string External, string Internal, string Guidance, int Priority, int Group);

    // Story order. Priority decides which roles survive in shorter decks (1 = always kept).
    private static readonly ArcRole[] Arc =
    {
        new(SlideKind.Bullets, "Why this matters now", "Why this matters now",
            "Set the scene: the trends, pressures or opportunities that make this topic important right now.", 1, 0),
        new(SlideKind.KeyStat, "The opportunity in one number", "The opportunity in one number",
            "Lead with one striking figure from the brief, or a clearly labelled goal if the brief has no figures.", 4, 0),
        new(SlideKind.TwoColumn, "Today versus a better way", "Where we are versus where we need to be",
            "Contrast the current challenge (left column) with the better approach (right column).", 2, 0),
        new(SlideKind.ThreeCards, "Three pillars of the approach", "Three pillars of the plan",
            "The three core elements of the solution or plan, each with a short explanation.", 1, 1),
        new(SlideKind.Process, "How it works, step by step", "How we will deliver it",
            "Four steps from getting started to seeing value.", 3, 1),
        new(SlideKind.Bullets, "What it means for you", "What it means for our teams",
            "Concrete benefits and changes for this audience.", 5, 1),
        new(SlideKind.Statement, "The big idea", "The big idea",
            "One memorable sentence that captures the core message of the talk.", 6, 1),
        new(SlideKind.Bullets, "What it looks like in practice", "What it looks like in practice",
            "A short, realistic scenario that shows the idea working day to day.", 7, 2),
        new(SlideKind.TwoColumn, "Common concerns and clear answers", "Risks and how we manage them",
            "Concerns or risks (left column) and how they are addressed (right column).", 8, 2),
        new(SlideKind.Process, "A simple path to get started", "Roadmap and milestones",
            "Four phases with indicative timing, from first conversation to scaled adoption.", 9, 2),
        new(SlideKind.ThreeCards, "Outcomes to expect", "Outcomes we will measure",
            "Three tangible outcomes, each with a short explanation of how it shows up.", 2, 2),
        new(SlideKind.Bullets, "Why Zava", "Decisions and support we need",
            "For customers: why Zava is the right partner. For colleagues: the decisions, owners and support needed.", 10, 2),
    };

    public static readonly string[] DefaultPartNames = { "Why it matters", "The approach", "Making it real" };

    public static bool HasAgenda(int slideCount) => slideCount >= 7;

    public static bool HasSections(int slideCount) => slideCount >= 13;

    /// <summary>Builds the empty slide sequence for a request (titles are filled in by the outline step).</summary>
    public static List<SlideContent> Build(DeckRequest request)
    {
        var n = request.ClampedSlideCount;
        var agenda = HasAgenda(n);
        var sections = HasSections(n);
        var contentCount = Math.Min(Arc.Length, n - 2 - (agenda ? 1 : 0) - (sections ? 3 : 0));

        var chosen = Arc
            .Select((role, index) => (role, index))
            .OrderBy(x => x.role.Priority).ThenBy(x => x.index)
            .Take(contentCount)
            .OrderBy(x => x.index)
            .Select(x => x.role)
            .ToList();

        var slides = new List<SlideContent>
        {
            new() { Kind = SlideKind.Title, Role = "Title slide", Group = -1 }
        };
        if (agenda)
            slides.Add(new SlideContent { Kind = SlideKind.Agenda, Role = "Agenda", Group = -1 });

        var lastGroup = -1;
        foreach (var role in chosen)
        {
            if (sections && role.Group != lastGroup)
                slides.Add(new SlideContent { Kind = SlideKind.Section, Role = "Section divider", Group = role.Group });
            lastGroup = role.Group;
            slides.Add(new SlideContent
            {
                Kind = role.Kind,
                Role = request.Audience == Audience.External ? role.External : role.Internal,
                Guidance = role.Guidance,
                Group = role.Group
            });
        }

        slides.Add(new SlideContent
        {
            Kind = SlideKind.Closing,
            Role = request.Audience == Audience.External ? "Next steps together" : "Next steps and owners",
            Guidance = request.Audience == Audience.External
                ? "Summarise the talk and offer soft, high-level next steps such as a workshop, a dedicated session or a hands-on experience."
                : "Summarise the talk and list concrete next steps, each with an owner or timeframe.",
            Group = 3
        });

        if (request.IncludeLocalAiAppendix)
            slides.Add(new SlideContent { Kind = SlideKind.LocalAiSummary, Role = "Appendix: how this deck was built", Group = 4 });

        return slides;
    }

    /// <summary>Slides whose title and key message come from the outline step.</summary>
    public static IEnumerable<SlideContent> OutlineSlides(IEnumerable<SlideContent> slides) =>
        slides.Where(s => s.NeedsModel);

    public static string EstimatedTalkTime(int slideCount) => $"~{Math.Max(5, (int)Math.Round(slideCount * 1.6 / 5.0) * 5)} min talk";
}
