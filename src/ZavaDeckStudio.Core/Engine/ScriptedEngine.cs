using System.Runtime.CompilerServices;
using ZavaDeckStudio.Core.Deck;

namespace ZavaDeckStudio.Core.Engine;

/// <summary>
/// A deterministic engine with realistic, slightly messy replies (markdown noise, numbering) for tests and
/// layout QA. It never claims to be live inference.
/// </summary>
public sealed class ScriptedEngine : ILocalTextEngine
{
    private readonly int _delayMs;

    public ScriptedEngine(int delayMs = 0) => _delayMs = delayMs;

    public EngineDescriptor Describe() => new()
    {
        Runtime = "Scripted test engine",
        ModelAlias = "scripted",
        ModelId = "scripted:1",
        Device = "CPU",
        Accelerator = "Test harness",
        ExecutionProvider = "none",
        IsReplay = true
    };

    public async IAsyncEnumerable<EngineChunk> StreamAsync(EngineCall call, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var reply = Reply(call);
        foreach (var piece in Tokenise(reply))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_delayMs > 0)
                await Task.Delay(_delayMs, cancellationToken);
            yield return new EngineChunk(piece, IsReplay: true);
        }
    }

    private static IEnumerable<string> Tokenise(string text)
    {
        var start = 0;
        for (var i = 1; i <= text.Length; i++)
        {
            if (i == text.Length || char.IsWhiteSpace(text[i]) && !char.IsWhiteSpace(text[i - 1]))
            {
                yield return text[start..i];
                start = i;
            }
        }
    }

    public static string Reply(EngineCall call)
    {
        if (call.Key == "outline")
        {
            var count = call.UserPrompt.Split('\n').Count(l => l.StartsWith("SLIDE ", StringComparison.Ordinal));
            var titles = new[]
            {
                "Why store teams need help now", "Hours lost to admin every week", "From firefighting to foresight",
                "Three pillars of the assistant", "How it works on the shop floor", "What it means for you",
                "Smarter stores start on the device", "A morning with the assistant", "Concerns, answered clearly",
                "A simple path to get started", "Outcomes you can expect", "Why Zava", "Let's build it together"
            };
            var lines = new List<string>
            {
                "**DECK TITLE:** Smarter stores with on-device AI",
                "SUBTITLE: How Zava helps store teams spend more time with customers",
                "PART 1: Why it matters", "PART 2: The approach", "PART 3: Making it real"
            };
            for (var i = 0; i < count; i++)
                lines.Add($"SLIDE {i + 1}: {titles[Math.Min(i, titles.Length - 1)]} | A clear, specific message for slide {i + 1}.");
            lines.Add("OPENING NOTES: Thank you for joining. Today is about giving store teams time back.");
            lines.Add("We will keep it practical and focused on what changes for your stores.");
            return string.Join('\n', lines);
        }

        var kind = Enum.TryParse<SlideKind>(call.Key.Split(':').ElementAtOrDefault(2), out var k) ? k : SlideKind.Bullets;
        var notes = "NOTES: Open with the customer's world, not the technology. Explain the point in plain words and give one example from a real store day. Pause for questions before moving on.";
        return kind switch
        {
            SlideKind.TwoColumn =>
                "TITLE: From firefighting to foresight\nLEFT: Today\n- Stock checks done by hand every morning\n- Answers buried in long policy documents\n- New starters wait for a manager to help\n"
                + "RIGHT: With the assistant\n- Gaps spotted before the doors open\n- Instant answers grounded in store guides\n- Confident new starters from day one\n" + notes,
            SlideKind.KeyStat =>
                "TITLE: Hours lost to admin every week\nSTAT: 6 hrs\nLABEL: Goal: time handed back to each store team weekly\n- Less time on manual checks and reports\n- More time on the shop floor with customers\n" + notes,
            SlideKind.ThreeCards =>
                "TITLE: Three pillars of the assistant\nCARD: Private by design | Runs on the store device, so customer and staff data stay in the store.\n"
                + "CARD: Works offline | Keeps helping when the network drops during the busiest hours.\nCARD: Grounded answers | Uses the store's own guides, so answers match local policy.\n" + notes,
            SlideKind.Process =>
                "TITLE: A simple path to get started\n1. STEP: Discover | A short workshop to map the store tasks that matter most.\n"
                + "2. STEP: Pilot | Try the assistant in two stores for four weeks.\n3. STEP: Measure | Review time saved and staff feedback together.\n4. STEP: Scale | Roll out region by region with training.\n" + notes,
            SlideKind.Statement =>
                "TITLE: The big idea\nSTATEMENT: The best store technology gives people time back, and keeps their data close.\n" + notes,
            SlideKind.Closing =>
                "TITLE: Let's build it together\nMESSAGE: On-device AI can give your store teams time back without moving data off site.\n"
                + "- A hands-on workshop with your store leaders\n- A dedicated session to shape a pilot\n- A visit to see it running on Zava devices\n" + notes,
            _ =>
                "TITLE: Why store teams need help now\n- **Peak trading** leaves little time for training\n- Teams juggle stock, pricing and service at once\n- Staff turnover means knowledge walks out the door\n- Customers expect instant, accurate answers\n" + notes,
        };
    }
}
