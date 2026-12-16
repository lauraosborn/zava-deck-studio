using System.Diagnostics;
using ZavaDeckStudio.Core.Deck;
using ZavaDeckStudio.Core.Pptx;

namespace ZavaDeckStudio.Services;

/// <summary>
/// Headless preflight and rehearsal, run before a demo:
///   ZavaDeckStudio.exe --warmup [--allow-gpu] [--samples 1,3] [--template path\to\yours.pptx] [--export path\replay.json]
/// Loads the model (NPU first; the GPU only with --allow-gpu, which is the presenter's explicit consent),
/// builds the sample decks live, records them for the labelled replay safety net, validates each .pptx and
/// writes a report to %LOCALAPPDATA%\ZavaDeckStudio\warmup.json.
/// </summary>
public static class WarmupRunner
{
    public static async Task<int> RunAsync(string[] cli)
    {
        var report = new Dictionary<string, object?> { ["started"] = DateTime.Now };
        var runs = new List<Dictionary<string, object?>>();
        report["runs"] = runs;
        try
        {
            var runtime = LocalAiRuntime.Instance;
            runtime.Consent.PreApproved = cli.Any(a => a.Equals("--allow-gpu", StringComparison.OrdinalIgnoreCase));
            await runtime.InitializeAsync();
            report["model"] = runtime.ModelAlias;
            report["modelId"] = runtime.ModelId;
            report["device"] = runtime.Device;
            report["executionProvider"] = runtime.ExecutionProvider;
            report["accelerator"] = runtime.Accelerator;
            report["npu"] = runtime.NpuOutcome;
            report["gpuConsent"] = runtime.Consent.LastDecision;
            report["loadSeconds"] = Math.Round(runtime.LoadMs / 1000, 1);
            report["warmupFirstTokenMs"] = Math.Round(runtime.WarmupFirstTokenMs);
            if (!runtime.IsLive)
            {
                report["result"] = $"NO-GO: {runtime.Status}";
                Json.Save(AppPaths.WarmupReport, report);
                return 2;
            }

            var selection = ParseSamples(cli);
            var engine = new DeckEngine(runtime);
            var output = Path.Combine(AppPaths.Decks, "Rehearsal");
            Directory.CreateDirectory(output);
            var failures = 0;

            // --template <path> rehearses the samples with your own template instead of the Zava ones.
            var templateIndex = Array.FindIndex(cli, a => a.Equals("--template", StringComparison.OrdinalIgnoreCase));
            var templateOverride = templateIndex >= 0 && templateIndex + 1 < cli.Length ? Path.GetFullPath(cli[templateIndex + 1]) : null;
            if (templateOverride is not null)
            {
                var check = TemplateInfo.Load(templateOverride);
                report["template"] = templateOverride;
                report["templateFit"] = check.FitForKind.ToDictionary(kv => kv.Key.ToString(), kv => $"{check.LayoutForKind[kv.Key]} ({kv.Value})");
                if (!check.IsUsable)
                {
                    report["result"] = $"NO-GO: template not usable: {check.Error}";
                    Json.Save(AppPaths.WarmupReport, report);
                    return 2;
                }
            }

            foreach (var index in selection)
            {
                var sample = SampleBrief.All[index];
                var request = new DeckRequest
                {
                    Topic = sample.Topic,
                    Brief = sample.Brief,
                    SlideCount = sample.Slides,
                    Audience = sample.Audience,
                    Detail = sample.Detail,
                    Notes = sample.Notes,
                    IncludeLocalAiAppendix = true,
                    TemplatePath = templateOverride ?? Path.Combine(AppPaths.Templates, sample.TemplateFile)
                };
                var run = new Dictionary<string, object?> { ["sample"] = sample.Label, ["template"] = Path.GetFileName(request.TemplatePath) };
                runs.Add(run);
                var sw = Stopwatch.StartNew();
                try
                {
                    engine.BeginBuild(request);
                    var builder = new DeckBuilder(engine, _ => { });
                    var result = await builder.BuildAsync(request, output, CancellationToken.None);
                    engine.CompleteBuild(true);
                    var info = TemplateInfo.Load(result.OutputPath);
                    run["output"] = result.OutputPath;
                    run["title"] = result.Plan.Title;
                    run["slides"] = result.Plan.Slides.Count;
                    run["seconds"] = Math.Round(sw.Elapsed.TotalSeconds, 1);
                    run["outputTokens"] = result.Stats.OutputTokens;
                    run["promptTokens"] = result.Stats.PromptTokens;
                    run["tokensPerSecond"] = Math.Round(result.Stats.TokensPerSecond, 1);
                    run["firstTokenMs"] = Math.Round(result.Stats.AverageFirstTokenMs);
                    run["calls"] = result.Stats.InferenceCalls;
                    run["retries"] = result.Stats.Retries;
                    run["fallbackSlides"] = result.Stats.FallbackSlides;
                    run["replayCalls"] = result.Stats.ReplayCalls;
                    run["readsBack"] = info.IsUsable;
                    run["slideTitles"] = result.Plan.Slides.Select(s => $"{s.Kind}: {s.Title}").ToList();
                    if (result.Stats.TokensPerSecond > 1)
                        UserSettings.Current.TypicalTokensPerSecond[runtime.ModelAlias] = Math.Round(result.Stats.TokensPerSecond, 1);
                    if (!info.IsUsable || result.Stats.ReplayCalls > 0)
                        failures++;
                }
                catch (Exception ex)
                {
                    engine.CompleteBuild(false);
                    run["error"] = ex.Message;
                    failures++;
                }
                Json.Save(AppPaths.WarmupReport, report);
            }
            UserSettings.Current.Save();

            var exportIndex = Array.FindIndex(cli, a => a.Equals("--export", StringComparison.OrdinalIgnoreCase));
            if (exportIndex >= 0 && exportIndex + 1 < cli.Length && File.Exists(AppPaths.UserReplay))
            {
                File.Copy(AppPaths.UserReplay, cli[exportIndex + 1], overwrite: true);
                report["exported"] = cli[exportIndex + 1];
            }

            report["result"] = failures == 0 ? "GO" : $"CHECK: {failures} run(s) need attention";
            report["finished"] = DateTime.Now;
            Json.Save(AppPaths.WarmupReport, report);
            return failures == 0 ? 0 : 1;
        }
        catch (Exception ex)
        {
            report["result"] = $"NO-GO: {ex.Message}";
            AppLog.Write($"Warm-up failed: {ex}");
            Json.Save(AppPaths.WarmupReport, report);
            return 3;
        }
    }

    private static List<int> ParseSamples(string[] cli)
    {
        var index = Array.FindIndex(cli, a => a.Equals("--samples", StringComparison.OrdinalIgnoreCase));
        if (index < 0 || index + 1 >= cli.Length)
            return Enumerable.Range(0, SampleBrief.All.Count).ToList();
        return cli[index + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => int.TryParse(s, out var n) ? n - 1 : -1)
            .Where(n => n >= 0 && n < SampleBrief.All.Count)
            .Distinct()
            .ToList();
    }
}
