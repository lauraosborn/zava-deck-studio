using ZavaDeckStudio.Core.Deck;

namespace ZavaDeckStudio.Core.Pptx;

/// <summary>The sample slides inside each Zava template: they show every layout in use and explain the template.</summary>
public static class TemplateShowcase
{
    public static DeckPlan Plan(ZavaTemplateSpec spec)
    {
        var request = new DeckRequest { Topic = spec.Name, Audience = Audience.External, IncludeLocalAiAppendix = false };
        var slides = new List<SlideContent>
        {
            new()
            {
                Kind = SlideKind.Title, Title = spec.Name, Subtitle = spec.Tagline, Eyebrow = "Zava PowerPoint template",
                Message = "Zava  |  Zava Deck Studio",
                Notes = $"{spec.Name} is one of the Zava templates pre-loaded in Zava Deck Studio. {spec.Description} Every slide in this file uses a named layout from the slide master, so Local AI can fill it with new content."
            },
            new()
            {
                Kind = SlideKind.Agenda, Title = "Inside this template",
                Bullets = new() { "Title, section and closing slides", "Content and comparison layouts", "Key figure, cards and process", "Statement slide for the big idea", "Speaker notes on every slide" },
                Notes = "These sample slides show each layout in the template. Open View, Slide Master to see the layouts and their placeholders."
            },
            new()
            {
                Kind = SlideKind.Section, Title = "Built for Local AI decks", Subtitle = "01", Eyebrow = "Part 1",
                Message = "Thirteen named layouts that an on-device model can fill",
                Notes = "Section dividers like this one break longer decks into parts."
            },
            new()
            {
                Kind = SlideKind.Bullets, Title = "How Zava Deck Studio uses this template",
                KeyMessage = "The template supplies the design. Local AI supplies the words.",
                Bullets = new()
                {
                    "Reads the slide master, layouts, theme colours and fonts",
                    "Removes these sample slides and keeps the design",
                    "Fills each layout's placeholders with on-device content",
                    "Adds speaker notes, footers and slide numbers"
                },
                Notes = "Nothing about the design is generated: the template supplies it. The model only writes the words, which keeps every deck on brand."
            },
            new()
            {
                Kind = SlideKind.Bullets, Title = "Tips for great results",
                Bullets = new()
                {
                    "Give a specific topic and a short brief with real facts and figures",
                    "Choose External for customer-facing decks and Internal for team updates",
                    "Pick Light detail for keynotes and Detailed for reading decks",
                    "Review every claim and figure before you present"
                },
                Notes = "The title and content layout gives longer points the full width of the slide."
            },
            new()
            {
                Kind = SlideKind.TwoColumn, Title = "From blank page to first draft",
                LeftHeading = "Building by hand",
                LeftBullets = new() { "Hours spent on structure and wording", "Copy and paste between old decks", "Inconsistent layouts and fonts" },
                RightHeading = "Building with Local AI",
                RightBullets = new() { "A full first draft in minutes", "Every slide uses the right layout", "Your brief never leaves the device" },
                Notes = "The comparison layout contrasts two ideas side by side. The right-hand panel is highlighted as the better option."
            },
            new()
            {
                Kind = SlideKind.KeyStat, Title = "Ready for any storyline", Stat = "13", StatLabel = "named layouts in this template",
                Bullets = new() { "From title slide to closing", "Each with clear placeholders", "Theme colours adapt everywhere" },
                Notes = "Use the key figure layout for one striking number. Keep the label short and back it up with two or three points."
            },
            new()
            {
                Kind = SlideKind.ThreeCards, Title = "Three design principles",
                Cards = new()
                {
                    new("Clear hierarchy", "Big titles, short points and generous space so ideas land quickly."),
                    new("Consistent brand", "Theme colours and fonts flow through every layout automatically."),
                    new("Made to edit", "Real placeholders, not pictures, so every word stays editable.")
                },
                Notes = "Three cards work well for pillars, principles or options."
            },
            new()
            {
                Kind = SlideKind.Process, Title = "From brief to finished deck",
                Cards = new()
                {
                    new("Read", "Open the template and map its layouts."),
                    new("Plan", "The local model outlines the storyline."),
                    new("Write", "Each slide and its notes are written on-device."),
                    new("Assemble", "The deck is saved with the template's design.")
                },
                Notes = "The process layout shows four steps from left to right."
            },
            new()
            {
                Kind = SlideKind.Statement, Title = "Local when it matters",
                Statement = "Your ideas stay on your device, from the first prompt to the final slide.",
                Attribution = "Zava Deck Studio",
                Notes = "The statement layout gives one big idea room to breathe."
            },
            new()
            {
                Kind = SlideKind.Closing, Title = "Make it yours",
                Message = "Edit the master, swap the colours, or bring your own template.",
                Bullets = new() { "Open View, Slide Master to explore the layouts", "Change the theme colours to suit your brand", "Load your own .pptx or .potx in Zava Deck Studio" },
                Notes = "Close with the main message and a few soft next steps."
            },
        };
        return new DeckPlan { Request = request, Title = spec.Name, Subtitle = spec.Tagline, Slides = slides };
    }

    /// <summary>
    /// A short sample deck used to preview an uploaded template: it shows how Zava Deck Studio will fill the
    /// template's own layouts before any model runs.
    /// </summary>
    public static DeckPlan UploadPreview(string templateName)
    {
        var request = new DeckRequest { Topic = templateName, Audience = Audience.External, IncludeLocalAiAppendix = false };
        var slides = new List<SlideContent>
        {
            new()
            {
                Kind = SlideKind.Title, Title = templateName, Subtitle = "Your template, ready for Local AI",
                Eyebrow = "Template preview", Message = "Zava Deck Studio",
                Notes = "A preview of how Zava Deck Studio fills this template. Every slide uses one of the template's own layouts."
            },
            new()
            {
                Kind = SlideKind.Bullets, Title = "Your design, new content",
                KeyMessage = "The template supplies the design. Local AI supplies the words.",
                Bullets = new()
                {
                    "Uses your slide master, layouts, colours and fonts",
                    "Fills each layout's own placeholders",
                    "Adds speaker notes to every slide",
                    "Runs entirely on this PC"
                },
                Notes = "Content slides use the template's title and content layout."
            },
            new()
            {
                Kind = SlideKind.TwoColumn, Title = "Side by side",
                LeftHeading = "Before", LeftBullets = new() { "Hours spent on structure", "Copy and paste from old decks" },
                RightHeading = "With Local AI", RightBullets = new() { "A first draft in minutes", "Your brief stays on this PC" },
                Notes = "Comparisons use the template's comparison or two-content layout."
            },
            new()
            {
                Kind = SlideKind.ThreeCards, Title = "Three ideas",
                Cards = new()
                {
                    new("Private", "Nothing leaves this PC."),
                    new("Offline", "No internet needed."),
                    new("On brand", "Your template, every time.")
                },
                Notes = "Pillars and steps are placed as text in the template's content layout."
            },
            new()
            {
                Kind = SlideKind.Closing, Title = "Ready when you are",
                Message = "Choose this template and press Build.",
                Bullets = new() { "Write a topic and a short brief", "Pick the length and audience", "Build the deck with Local AI" },
                Notes = "The closing slide uses the template's closing layout if it has one."
            },
        };
        return new DeckPlan { Request = request, Title = templateName, Subtitle = "Template preview", Slides = slides };
    }
}
