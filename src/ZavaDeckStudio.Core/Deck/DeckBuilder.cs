using System.Diagnostics;
using System.Globalization;
using System.Text;
using ZavaDeckStudio.Core.Engine;
using ZavaDeckStudio.Core.Pptx;

namespace ZavaDeckStudio.Core.Deck;

/// <summary>
/// Builds a deck end to end: read the template, plan the storyline, write every slide and its speaker notes
/// with the on-device model (one inference call per slide), then assemble the .pptx from the template's own
/// masters and layouts. Raises a <see cref="BuildUpdate"/> for every step so the UI can narrate the build.
/// </summary>
public sealed class DeckBuilder
{
    private const int TemplateWeight = 30;
    private const int AssembleWeight = 60;
    private const double DefaultTokensPerSecond = 30;
    private const double DefaultFirstTokenMs = 700;

    private readonly ILocalTextEngine _engine;
    private readonly Action<BuildUpdate> _report;
    private readonly List<BuildStep> _steps = new();
    private readonly BuildStats _stats = new();
    private readonly Stopwatch _clock = new();
    private double _observedTps;

    public DeckBuilder(ILocalTextEngine engine, Action<BuildUpdate> report)
    {
        _engine = engine;
        _report = report;
    }

    public IReadOnlyList<BuildStep> Steps => _steps;

    /// <summary>Speed measured before the build (for example by the warm-up), so time estimates appear immediately.</summary>
    public double InitialTokensPerSecond { get; init; }

    /// <summary>Time to first token measured before the build.</summary>
    public double InitialFirstTokenMs { get; init; }

    public async Task<DeckBuildResult> BuildAsync(DeckRequest request, string outputFolder, CancellationToken ct)
    {
        _clock.Restart();
        var engine = _engine.Describe();

        // ---- Step 1: template
        var templateStep = AddStep("template", "Reading the PowerPoint template", false, TemplateWeight);
        var slides = DeckStructure.Build(request);
        var outlineCall = PromptBuilder.Outline(request, slides);
        var outlineStep = AddStep("outline", "Planning the storyline", true, outlineCall.ExpectedTokens);
        var plan = new DeckPlan { Request = request, Slides = slides };
        var slideSteps = new Dictionary<SlideContent, BuildStep>();
        for (var i = 0; i < slides.Count; i++)
        {
            var s = slides[i];
            var expected = s.NeedsModel ? PromptBuilder.ExpectedTokens(s.Kind, request) : 0;
            slideSteps[s] = AddStep($"slide-{i + 1}", $"Slide {i + 1}: {s.Role}", s.NeedsModel, expected, i);
        }
        var assembleStep = AddStep("assemble", "Assembling the deck with the template's layouts", false, AssembleWeight);
        Raise("Preparing the build", null, null, stepsChanged: true);

        Start(templateStep);
        TemplateInfo template;
        try
        {
            template = await Task.Run(() => TemplateInfo.Load(request.TemplatePath), ct);
            if (!template.IsUsable)
                throw new InvalidOperationException(template.Error ?? "The template could not be read.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Fail(templateStep, ex.Message);
            throw;
        }
        templateStep.Detail = $"{template.Name}: {template.LayoutNames.Count} layouts, theme fonts {template.MajorFont} / {template.MinorFont}. "
                              + (template.SampleSlideCount > 0 ? $"{template.SampleSlideCount} sample slides will be replaced." : "No sample slides.");
        Complete(templateStep);

        // ---- Step 2: outline
        Start(outlineStep, $"{engine.ModelAlias} is planning {slides.Count(s => s.NeedsModel)} content slides on the {engine.Device}");
        var titleSlide = slides[0];
        var outlineText = await RunCallAsync(outlineCall, outlineStep, titleSlide, ct, partial =>
        {
            // Only show a value once its line is complete, so the preview never shows half-typed titles.
            var settled = CompleteLines(partial);
            var title = ResponseParser.PeekValue(settled, "DECK TITLE");
            if (title.Length > 0)
                titleSlide.Title = title;
            var subtitle = ResponseParser.PeekValue(settled, "SUBTITLE");
            if (subtitle.Length > 0)
                titleSlide.Subtitle = subtitle;
        });
        var outline = ResponseParser.ParseOutline(outlineText);
        ApplyOutline(plan, outline, request);
        outlineStep.Detail = $"\"{plan.Title}\": {plan.Slides.Count} slides planned";
        Complete(outlineStep, outline.Slides.Count == 0 ? StepState.Warning : StepState.Done);
        ComposeFixedSlides(plan, request);
        foreach (var (s, step) in slideSteps)
        {
            step.SlideTitle = string.IsNullOrWhiteSpace(s.Title) ? s.Role : s.Title;
            step.Title = $"Slide {plan.Slides.IndexOf(s) + 1}: {step.SlideTitle}";
        }
        Raise("Storyline ready", outlineStep, titleSlide, 0, stepsChanged: true);
        foreach (var s in plan.Slides.Where(s => !s.NeedsModel && s.Kind != SlideKind.LocalAiSummary))
        {
            var step = slideSteps[s];
            step.Detail = s.Kind switch
            {
                SlideKind.Title => "Title and opening notes from the storyline",
                SlideKind.Agenda => "Agenda composed from the storyline",
                SlideKind.Section => "Section divider",
                _ => step.Detail
            };
            Complete(step);
            Raise(step.Title, step, s, plan.Slides.IndexOf(s));
        }

        // ---- Step 3: each content slide
        for (var i = 0; i < plan.Slides.Count; i++)
        {
            var slide = plan.Slides[i];
            if (!slide.NeedsModel)
                continue;
            ct.ThrowIfCancellationRequested();
            var step = slideSteps[slide];
            step.Phase = BuildPhase.Writing;
            Start(step, $"Writing \"{slide.Title}\" and its speaker notes");
            var spec = DetailSpec.For(request.Detail);
            var call = PromptBuilder.Slide(request, plan, slide, i + 1);
            var working = slide.Clone();
            var text = await RunCallAsync(call, step, slide, ct, partial =>
            {
                var preview = working.Clone();
                ResponseParser.ParseSlide(partial, preview, spec);
                // Keep the planned title until the model has finished its TITLE line.
                var settledTitle = ResponseParser.PeekValue(CompleteLines(partial), "TITLE");
                preview.Title = settledTitle.Length > 0
                    ? ResponseParser.LimitWords(ResponseParser.StripTrailingStop(settledTitle), 10)
                    : working.Title;
                CopyInto(preview, slide);
            });

            var parsed = slide.Clone();
            var ok = ResponseParser.ParseSlide(text, parsed, spec);
            if (!ok)
            {
                _stats.Retries++;
                step.Phase = BuildPhase.Reformatting;
                step.Detail = "Reply did not follow the format; asking the model again";
                step.ExpectedTokens += call.ExpectedTokens;
                Raise(step.Detail, step, slide, i);
                var retry = call with
                {
                    Key = call.Key + ":retry",
                    Temperature = 0.2f,
                    UserPrompt = call.UserPrompt + $"\n\nIMPORTANT: {PromptBuilder.RetryHint(parsed, spec)} Reply using exactly the format above, starting with TITLE:."
                };
                var firstAttempt = parsed;
                text = await RunCallAsync(retry, step, slide, ct, null);
                parsed = working.Clone();
                ok = ResponseParser.ParseSlide(text, parsed, spec);
                if (!ok && firstAttempt.Kind == SlideKind.TwoColumn && parsed.LeftBullets.Count == 0 && firstAttempt.LeftBullets.Count > 0)
                    parsed = firstAttempt;
            }
            if (!ok)
            {
                Fallback.Fill(parsed, request, i);
                _stats.FallbackSlides++;
            }
            else if (ResponseParser.CountWords(parsed.Notes) < PromptBuilder.NotesMinimumWords(request))
            {
                // Small models sometimes skimp on (or skip) the notes: ask once more, for the notes only.
                var original = parsed.Notes;
                var notesCall = PromptBuilder.Notes(request, plan, parsed, i + 1);
                step.ExpectedTokens += notesCall.ExpectedTokens;
                step.Phase = BuildPhase.WritingNotes;
                step.Detail = "Writing fuller speaker notes";
                Raise(step.Detail, step, parsed, i);
                var notesText = await RunCallAsync(notesCall, step, parsed, ct, partial =>
                {
                    var draft = ResponseParser.ParseNotes(partial);
                    if (draft.Length > original.Length)
                        parsed.Notes = draft;
                });
                var notes = ResponseParser.ParseNotes(notesText);
                parsed.Notes = ResponseParser.CountWords(notes) >= ResponseParser.CountWords(original) ? notes : original;
            }
            parsed.IsReplay = slide.IsReplay || parsed.IsReplay;
            plan.Slides[i] = parsed;
            slideSteps.Remove(slide);
            slideSteps[parsed] = step;
            // The feed shows the title the model actually wrote, once the slide is finished.
            if (!string.IsNullOrWhiteSpace(parsed.Title))
            {
                step.SlideTitle = parsed.Title;
                step.Title = $"Slide {i + 1}: {parsed.Title}";
            }
            step.Detail = Describe(parsed, step);
            Complete(step, parsed.IsFallback ? StepState.Warning : StepState.Done);
            Raise(step.Title, step, parsed, i);
        }

        ComposeFixedSlides(plan, request);

        // ---- Step 4: appendix + assemble
        var appendix = plan.Slides.FirstOrDefault(s => s.Kind == SlideKind.LocalAiSummary);
        if (appendix is not null)
        {
            var step = slideSteps[appendix];
            ComposeLocalAiSlide(appendix, engine, template, request);
            step.Detail = "Local AI summary composed from this build's measurements";
            Complete(step);
            Raise(step.Title, step, appendix, plan.Slides.IndexOf(appendix));
        }

        Start(assembleStep, $"Applying {template.Name} masters and layouts, adding speaker notes");
        Directory.CreateDirectory(outputFolder);
        var output = UniquePath(outputFolder, plan.Title);
        try
        {
            await Task.Run(() => PptxDeckWriter.Write(plan, template, output, engine), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Fail(assembleStep, ex.Message);
            throw;
        }
        assembleStep.Detail = $"Saved {Path.GetFileName(output)} ({plan.Slides.Count} slides with speaker notes)";
        Complete(assembleStep);
        _stats.Elapsed = _clock.Elapsed;
        Raise("Deck ready", assembleStep, null, -1);

        return new DeckBuildResult
        {
            Plan = plan,
            OutputPath = output,
            Stats = _stats.Snapshot(),
            Steps = _steps.ToList(),
            Engine = engine,
            TemplateName = template.Name,
            Duration = _clock.Elapsed
        };
    }

    private async Task<string> RunCallAsync(EngineCall call, BuildStep step, SlideContent slide, CancellationToken ct, Action<string>? onPartial)
    {
        var sb = new StringBuilder();
        var watch = Stopwatch.StartNew();
        double firstToken = -1;
        var tokens = 0;
        int? reportedCompletion = null;
        var lastPreview = 0;
        _stats.InferenceCalls++;
        _stats.PromptTokens += EstimateTokens(call.SystemPrompt) + EstimateTokens(call.UserPrompt);

        await foreach (var chunk in _engine.StreamAsync(call, ct).WithCancellation(ct))
        {
            if (chunk.IsReplay && !step.IsReplay)
            {
                step.IsReplay = true;
                slide.IsReplay = true;
                _stats.ReplayCalls++;
            }
            if (chunk.PromptTokens is { } exactPrompt)
            {
                _stats.PromptTokens += exactPrompt - (EstimateTokens(call.SystemPrompt) + EstimateTokens(call.UserPrompt));
                _stats.PromptTokensEstimated = false;
            }
            if (chunk.CompletionTokens is { } completion)
                reportedCompletion = completion;
            if (string.IsNullOrEmpty(chunk.Text))
                continue;

            if (firstToken < 0)
            {
                firstToken = watch.Elapsed.TotalMilliseconds;
                if (!chunk.IsReplay)
                {
                    _stats.FirstTokenMsTotal += firstToken;
                    _stats.FirstTokenSamples++;
                }
            }
            sb.Append(chunk.Text);
            tokens++;
            _stats.OutputTokens++;
            step.Tokens++;
            var genSeconds = Math.Max(0.001, (watch.Elapsed.TotalMilliseconds - firstToken) / 1000.0);
            step.TokensPerSecond = tokens > 1 ? (tokens - 1) / genSeconds : 0;
            if (!chunk.IsReplay && tokens > 8)
                _observedTps = _observedTps <= 0 ? step.TokensPerSecond : _observedTps * 0.8 + step.TokensPerSecond * 0.2;

            if (onPartial is not null && tokens - lastPreview >= 6)
            {
                lastPreview = tokens;
                onPartial(sb.ToString());
                Raise(step.Detail, step, slide, step.SlideIndex);
            }
            else if (tokens % 3 == 0)
            {
                Raise(step.Detail, step, null, step.SlideIndex);
            }
        }

        if (reportedCompletion is { } exact && exact > 0)
        {
            _stats.OutputTokens += exact - tokens;
            step.Tokens += exact - tokens;
        }
        watch.Stop();
        var seconds = firstToken >= 0 ? watch.Elapsed.TotalSeconds - firstToken / 1000.0 : watch.Elapsed.TotalSeconds;
        if (!step.IsReplay)
            _stats.GenerationSeconds += Math.Max(0.001, seconds);
        step.Seconds += watch.Elapsed.TotalSeconds;
        if (onPartial is not null)
            onPartial(sb.ToString());
        return sb.ToString();
    }

    private static void CopyInto(SlideContent source, SlideContent target)
    {
        target.Title = string.IsNullOrWhiteSpace(source.Title) ? target.Title : source.Title;
        target.Bullets = source.Bullets;
        target.LeftHeading = source.LeftHeading;
        target.RightHeading = source.RightHeading;
        target.LeftBullets = source.LeftBullets;
        target.RightBullets = source.RightBullets;
        target.Stat = source.Stat;
        target.StatLabel = source.StatLabel;
        target.Cards = source.Cards;
        target.Statement = source.Statement;
        target.Message = source.Message;
        target.Notes = source.Notes;
    }

    private static void ApplyOutline(DeckPlan plan, OutlineResult outline, DeckRequest request)
    {
        plan.Title = string.IsNullOrWhiteSpace(outline.Title) ? ResponseParser.LimitWords(request.Topic, 10) : outline.Title;
        plan.Subtitle = string.IsNullOrWhiteSpace(outline.Subtitle) ? "" : ResponseParser.StripTrailingStop(outline.Subtitle);
        plan.Parts = Enumerable.Range(1, 3)
            .Select(i => outline.Parts.TryGetValue(i, out var p) && p.Length > 0 ? p : DeckStructure.DefaultPartNames[i - 1])
            .ToList();

        var number = 0;
        foreach (var slide in plan.Slides.Where(s => s.NeedsModel))
        {
            number++;
            if (outline.Slides.TryGetValue(number, out var entry))
            {
                slide.Title = entry.Title;
                slide.KeyMessage = entry.KeyMessage;
            }
            else
            {
                slide.Title = slide.Role;
            }
        }

        var title = plan.Slides[0];
        title.Title = plan.Title;
        title.Subtitle = plan.Subtitle;
        title.Notes = outline.OpeningNotes;
    }

    /// <summary>Title, agenda and section slides come from the storyline, not extra inference calls.</summary>
    private static void ComposeFixedSlides(DeckPlan plan, DeckRequest request)
    {
        var date = DateTime.Now.ToString("d MMMM yyyy", CultureInfo.GetCultureInfo("en-GB"));
        var content = plan.Slides.Where(s => s.NeedsModel && s.Kind != SlideKind.Closing).ToList();
        var sections = plan.Slides.Any(s => s.Kind == SlideKind.Section);

        foreach (var slide in plan.Slides)
        {
            switch (slide.Kind)
            {
                case SlideKind.Title:
                    slide.Title = plan.Title;
                    slide.Subtitle = plan.Subtitle;
                    slide.Eyebrow = request.Audience == Audience.External ? "Customer briefing" : "Internal briefing";
                    slide.Message = $"Zava  |  {date}";
                    if (string.IsNullOrWhiteSpace(slide.Notes))
                        slide.Notes = $"Welcome everyone. Today we will look at {request.Topic.Trim().TrimEnd('.')} and what it means for {(request.Audience == Audience.External ? "your organisation" : "our teams")}.";
                    break;

                case SlideKind.Agenda:
                    slide.Title = "Agenda";
                    slide.Bullets = sections
                        ? plan.Parts.ToList()
                        : content.Select(s => s.Title).Take(6).ToList();
                    slide.Notes = $"Here is how the session runs: {JoinNatural(slide.Bullets)}. "
                                  + "Questions are welcome at any point.";
                    break;

                case SlideKind.Section:
                    var index = Math.Clamp(slide.Group, 0, 2);
                    slide.Title = plan.Parts.ElementAtOrDefault(index) ?? DeckStructure.DefaultPartNames[index];
                    slide.Subtitle = (index + 1).ToString("00", CultureInfo.InvariantCulture);
                    slide.Eyebrow = $"Part {index + 1}";
                    var inGroup = plan.Slides.Where(s => s.NeedsModel && s.Group == slide.Group).Select(s => s.Title).ToList();
                    slide.Message = string.Join("  ·  ", inGroup.Take(4));
                    slide.Notes = $"Part {index + 1}: {slide.Title}. This part covers {JoinNatural(inGroup)}.";
                    break;
            }
        }
    }

    private void ComposeLocalAiSlide(SlideContent slide, EngineDescriptor engine, TemplateInfo template, DeckRequest request)
    {
        var elapsed = _clock.Elapsed;
        slide.Title = "How this deck was built with Local AI";
        slide.Eyebrow = "Appendix";
        slide.Metrics = new List<CardItem>
        {
            new(engine.IsReplay ? "Replay" : engine.Device, engine.IsReplay ? "recorded on-device output" : "ran the model on this PC"),
            new(_stats.InferenceCalls.ToString(CultureInfo.InvariantCulture), "on-device inference calls"),
            new(_stats.OutputTokens.ToString("N0", CultureInfo.InvariantCulture), "tokens written locally"),
            new("0 bytes", "sent to the cloud"),
        };
        var tps = _stats.TokensPerSecond;
        slide.Bullets = new List<string>
        {
            $"Model: {engine.ModelAlias} ({engine.ModelId}) running in-process with {engine.Runtime}",
            $"Hardware: {engine.Accelerator}{(string.IsNullOrWhiteSpace(engine.ExecutionProvider) ? "" : $" via {engine.ExecutionProvider}")}",
            $"Template: {template.Name}, using its own slide masters, layouts and theme",
            $"Built in {FormatDuration(elapsed)}{(tps > 0 ? $" at {tps:F0} tokens per second" : "")}, with no internet connection required",
        };
        slide.Notes = "This appendix shows how the deck was made. Every slide and every speaker note was planned and written by a language model "
                      + $"running on this PC, through {engine.Runtime}, on the {engine.Device}. The brief never left the device and no cloud service was called. "
                      + "As with any AI-generated content, review the claims and figures before presenting.";
        if (request.Audience == Audience.External)
            slide.Notes += " Remove this slide before sharing the deck if it is not relevant to the audience.";
    }

    private static string Describe(SlideContent slide, BuildStep step)
    {
        var what = slide.Kind switch
        {
            SlideKind.TwoColumn => $"two columns ({slide.LeftBullets.Count} + {slide.RightBullets.Count} points)",
            SlideKind.KeyStat => $"key figure \"{slide.Stat}\"",
            SlideKind.ThreeCards => "three cards",
            SlideKind.Process => $"{slide.Cards.Count}-step process",
            SlideKind.Statement => "headline statement",
            SlideKind.Closing => $"closing message and {slide.Bullets.Count} next steps",
            _ => $"{slide.Bullets.Count} bullets"
        };
        var notes = ResponseParser.CountWords(slide.Notes);
        var source = slide.IsFallback ? " (composed from the brief)" : slide.IsReplay ? " (replay)" : "";
        return $"{what}, {notes}-word speaker notes, {step.Tokens} tokens{source}";
    }

    private BuildStep AddStep(string id, string title, bool inference, int expected, int slideIndex = -1)
    {
        var step = new BuildStep { Id = id, Title = title, IsInference = inference, ExpectedTokens = expected, SlideIndex = slideIndex };
        _steps.Add(step);
        return step;
    }

    private void Start(BuildStep step, string? detail = null)
    {
        step.State = StepState.Running;
        if (detail is not null)
            step.Detail = detail;
        Raise(step.Detail.Length > 0 ? step.Detail : step.Title, step, null, step.SlideIndex);
    }

    private void Complete(BuildStep step, StepState state = StepState.Done)
    {
        step.State = state;
    }

    private void Fail(BuildStep step, string message)
    {
        step.State = StepState.Failed;
        step.Detail = message;
        Raise(message, step, null, step.SlideIndex);
    }

    private void Raise(string message, BuildStep? step, SlideContent? slide, int slideIndex = -1, bool stepsChanged = false)
    {
        _stats.Elapsed = _clock.Elapsed;
        var (progress, remaining) = Estimate();
        _report(new BuildUpdate(message, step, progress, remaining, slideIndex, slide?.Clone(), _stats.Snapshot(), stepsChanged));
    }

    /// <summary>Progress weighted by expected tokens; time left from measured throughput.</summary>
    private (double progress, TimeSpan? remaining) Estimate()
    {
        double total = 0, done = 0, remainingTokens = 0;
        var remainingCalls = 0;
        foreach (var step in _steps)
        {
            var weight = Math.Max(step.ExpectedTokens, step.IsInference ? 1 : 0);
            if (weight == 0)
                weight = 4;
            total += weight;
            switch (step.State)
            {
                case StepState.Done or StepState.Warning or StepState.Failed:
                    done += weight;
                    break;
                case StepState.Running:
                    var partial = Math.Min(step.Tokens, weight * 0.95);
                    done += partial;
                    remainingTokens += step.IsInference ? Math.Max(0, weight - partial) : 0;
                    break;
                default:
                    if (step.IsInference)
                    {
                        remainingTokens += weight;
                        remainingCalls++;
                    }
                    break;
            }
        }

        var progress = total > 0 ? Math.Clamp(done / total, 0, 1) : 0;
        if (_observedTps <= 0 && _stats.OutputTokens < 10 && InitialTokensPerSecond <= 0)
            return (progress, null);
        var tps = _observedTps > 0 ? _observedTps : InitialTokensPerSecond > 0 ? InitialTokensPerSecond : DefaultTokensPerSecond;
        var ttft = _stats.AverageFirstTokenMs > 0 ? _stats.AverageFirstTokenMs : InitialFirstTokenMs > 0 ? InitialFirstTokenMs : DefaultFirstTokenMs;
        var seconds = remainingTokens / tps + remainingCalls * ttft / 1000.0
                      + (_steps.Any(s => s.Id == "assemble" && s.State is StepState.Pending or StepState.Running) ? 1.5 : 0);
        return (progress, TimeSpan.FromSeconds(Math.Max(0, seconds)));
    }

    public static int EstimateTokens(string text) => string.IsNullOrEmpty(text) ? 0 : (int)Math.Ceiling(text.Length / 3.8);

    /// <summary>The finished lines of a streaming reply (everything up to the last line break).</summary>
    private static string CompleteLines(string partial)
    {
        var end = partial.LastIndexOf('\n');
        return end < 0 ? "" : partial[..end];
    }

    public static string FormatDuration(TimeSpan span) =>
        span.TotalMinutes >= 1 ? $"{(int)span.TotalMinutes} min {span.Seconds} s" : $"{span.TotalSeconds:F0} s";

    private static string JoinNatural(IReadOnlyList<string> items) => items.Count switch
    {
        0 => "the key points",
        1 => items[0],
        _ => string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1]
    };

    private static string UniquePath(string folder, string title)
    {
        var slug = new string((title ?? "Deck").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c).ToArray()).Trim();
        if (slug.Length > 70)
            slug = slug[..70].Trim();
        if (slug.Length == 0)
            slug = "Zava deck";
        var stamp = DateTime.Now.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture);
        var path = Path.Combine(folder, $"{slug} - {stamp}.pptx");
        for (var i = 2; File.Exists(path); i++)
            path = Path.Combine(folder, $"{slug} - {stamp} ({i}).pptx");
        return path;
    }
}
