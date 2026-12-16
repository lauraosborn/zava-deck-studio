using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.AI.Foundry.Local;
using Microsoft.Extensions.Logging.Abstractions;

namespace ZavaDeckStudio.Services;

public enum RuntimeState
{
    Starting,
    Downloading,
    Preparing,
    WarmingUp,
    Ready,
    Replay
}

/// <summary>A chat model offered in the details drawer, with the build this PC would run.</summary>
public sealed record ModelOption(string Alias, string Label, string VariantId, string Device, string ExecutionProvider, bool Cached, int? SizeMb, bool Recommended)
{
    public override string ToString() =>
        $"{Alias}{(Recommended ? " (recommended)" : "")} · {Device} · {(Cached ? "ready on this PC" : SizeMb is { } mb ? $"{mb / 1024.0:F1} GB download" : "download")}";
}

/// <summary>
/// Owns the in-process Foundry Local runtime.
///
/// Inference hierarchy (Surface AI Factory):
///   1. The model on the NPU, always attempted first
///   2. The GPU, only after the presenter explicitly approves it
///   3. Replay of outputs recorded on this device, always labelled
/// A first-token watchdog moves a stalled call to replay so a build never hangs on stage.
/// </summary>
public sealed class LocalAiRuntime
{
    public const string PrimaryModel = "phi-4-mini";
    public const int FirstTokenTimeoutSeconds = 45;

    /// <summary>Curated chat models that write good slide copy, in order of preference.</summary>
    public static readonly string[] CandidateModels = { "phi-4-mini", "qwen2.5-7b", "mistral-7b-v0.2", "phi-3.5-mini", "qwen3-4b", "qwen2.5-1.5b" };

    public static LocalAiRuntime Instance { get; } = new();

    private ICatalog? _catalog;
    private Task? _init;
    private readonly SemaphoreSlim _switch = new(1, 1);

    public event Action? Changed;

    public NpuTelemetryService Telemetry { get; } = new(AppPaths.Telemetry);
    public UtilisationMonitor Monitor { get; } = new();
    public GpuFallbackConsentService Consent { get; } = new();
    public ReplayLibrary Replay { get; private set; } = ReplayLibrary.Load();

    public IInferenceService Llm { get; private set; } = new ReplayOnlyService();
    public RuntimeState State { get; private set; } = RuntimeState.Starting;
    public string Status { get; private set; } = "Starting Foundry Local...";
    public string ModelAlias { get; private set; } = PrimaryModel;
    public string ModelId { get; private set; } = "";
    public string Device { get; private set; } = "Starting";
    public string ExecutionProvider { get; private set; } = "";
    public string Accelerator { get; private set; } = "";
    public string License { get; private set; } = "";
    public int? ModelSizeMb { get; private set; }
    public string NpuOutcome { get; private set; } = "";
    public double LoadMs { get; private set; }
    public double WarmupFirstTokenMs { get; private set; }
    public List<ModelOption> Models { get; } = new();

    /// <summary>Presenter safety net (Ctrl+R): builds use recorded on-device output, labelled REPLAY.</summary>
    public bool ForceReplay { get; set; }

    public bool IsGenerating { get; private set; }
    public int LiveTokens { get; private set; }
    public double LastTokensPerSecond { get; private set; }
    public double LastFirstTokenMs { get; private set; }
    public long SessionPromptTokens { get; private set; }
    public long SessionOutputTokens { get; private set; }

    public bool IsModelLoaded => Llm is FoundryLocalChatService { IsReady: true };
    public bool IsLive => IsModelLoaded && !ForceReplay;

    /// <summary>"GPU (WebGPU)" or "NPU (OpenVINO)", for the header.</summary>
    public string WhereLabel => !IsModelLoaded ? Device
        : string.IsNullOrEmpty(ExecutionProvider) ? Device : $"{Device} · {ExecutionProvider}";

    public Task InitializeAsync() => _init ??= InitializeCoreAsync();

    private async Task InitializeCoreAsync()
    {
        try
        {
            await Telemetry.DetectNpuAsync();
            Status = "Starting Foundry Local on this PC...";
            Raise();
            await Task.Run(MirrorFoundryCliModels);

            await FoundryLocalManager.CreateAsync(new Configuration
            {
                AppName = "ZavaDeckStudio",
                AppDataDir = AppPaths.Root,
                ModelCacheDir = AppPaths.Models,
                LogsDir = AppPaths.Logs,
                LogLevel = Microsoft.AI.Foundry.Local.LogLevel.Warning
            }, NullLogger.Instance);

            Status = "Registering execution providers...";
            Raise();
            try
            {
                await FoundryLocalManager.Instance.DownloadAndRegisterEpsAsync();
            }
            catch (Exception ex)
            {
                // Offline is fine once the providers have been registered once.
                AppLog.Write($"EP registration warning: {ex.Message}");
            }
            _catalog = await FoundryLocalManager.Instance.GetCatalogAsync();
            await RefreshModelsAsync();
        }
        catch (Exception ex)
        {
            AppLog.Write($"Foundry Local start failed: {ex}");
            EnterReplay($"Foundry Local could not start ({ex.Message})");
            return;
        }

        var preferred = UserSettings.Current.PreferredModel;
        await LoadAsync(string.IsNullOrWhiteSpace(preferred) ? PrimaryModel : preferred);
    }

    private async Task RefreshModelsAsync()
    {
        if (_catalog is null)
            return;
        Models.Clear();
        foreach (var alias in CandidateModels)
        {
            try
            {
                var model = await _catalog.GetModelAsync(alias);
                if (model is null)
                    continue;
                var best = PickVariant(model, DeviceType.NPU) ?? PickVariant(model, DeviceType.GPU);
                if (best is null)
                    continue;
                var device = best.Info.Runtime?.DeviceType == DeviceType.NPU ? "NPU" : "GPU";
                Models.Add(new ModelOption(alias, best.Info.DisplayName ?? alias, best.Id, device,
                    FriendlyProvider(best.Info.Runtime?.ExecutionProvider), best.Info.Cached, best.Info.FileSizeMb, alias == PrimaryModel));
            }
            catch (Exception ex)
            {
                AppLog.Write($"Catalog lookup failed for {alias}: {ex.Message}");
            }
        }
        Raise();
    }

    private static IModel? PickVariant(IModel model, DeviceType type) =>
        model.Variants.Where(v => v.Info.Runtime?.DeviceType == type)
            .OrderByDescending(v => v.Info.Cached)
            .ThenByDescending(v => v.Info.Version)
            .FirstOrDefault();

    /// <summary>Load a model NPU-first, then on the GPU with consent, otherwise fall back to labelled replay.</summary>
    public async Task LoadAsync(string alias)
    {
        if (_catalog is null)
            return;

        await _switch.WaitAsync();
        try
        {
            if (Llm is FoundryLocalChatService previous)
            {
                try { await previous.UnloadAsync(); } catch (Exception ex) { AppLog.Write($"Unload failed: {ex.Message}"); }
            }
            Llm = new ReplayOnlyService();
            ModelAlias = alias;
            State = RuntimeState.Preparing;
            Device = "Preparing";
            Status = $"Preparing {alias}...";
            Raise();

            var model = await _catalog.GetModelAsync(alias) ?? throw new InvalidOperationException($"'{alias}' is not in the Foundry Local catalog.");
            var selector = new InferenceHardwareSelector(new HardwareCapabilityService(), Consent, Telemetry);
            LoadMs = 0;
            var service = await selector.SelectAsync(
                alias,
                npuFactory: ct => LoadVariantAsync(model, HardwareTier.Npu, ct),
                gpuFactory: ct => LoadVariantAsync(model, HardwareTier.Gpu, ct),
                footprintMb: PickVariant(model, DeviceType.NPU)?.Info.FileSizeMb);
            NpuOutcome = selector.LastNpuOutcome;

            if (service is FoundryLocalChatService chat)
            {
                Llm = chat;
                ModelId = chat.ModelId;
                if (chat.ActiveTier == HardwareTier.Npu && !SharedModelSettings.Current.NpuCompiledModels.Contains(chat.ModelId))
                {
                    SharedModelSettings.Current.NpuCompiledModels.Add(chat.ModelId);
                    SharedModelSettings.Current.Save();
                }
                await WarmUpAsync();
                State = RuntimeState.Ready;
                Status = $"Ready: {ModelAlias} on this PC's {Device} (loaded in {LoadMs / 1000:F0} s)";
                AppLog.Write(Status);
                if (UserSettings.Current.PreferredModel != alias && alias != PrimaryModel)
                {
                    UserSettings.Current.PreferredModel = alias;
                    UserSettings.Current.Save();
                }
            }
            else
            {
                EnterReplay(Consent.LastDecision.StartsWith("declined", StringComparison.Ordinal)
                    ? "the GPU was not approved"
                    : "the on-device model could not be loaded");
            }
        }
        catch (Exception ex)
        {
            AppLog.Write($"Model load failed: {ex}");
            EnterReplay(ex.Message);
        }
        finally
        {
            _switch.Release();
            await RefreshModelsAsync();
            Raise();
        }
    }

    private async Task<IInferenceService> LoadVariantAsync(IModel model, HardwareTier tier, CancellationToken ct)
    {
        var type = tier == HardwareTier.Npu ? DeviceType.NPU : DeviceType.GPU;
        var variant = PickVariant(model, type)
                      ?? throw new InvalidOperationException($"No {type} build of {model.Alias} is published for this PC.");
        model.SelectVariant(variant);
        ModelId = variant.Id;
        Device = tier == HardwareTier.Npu ? "NPU" : "GPU";
        ExecutionProvider = FriendlyProvider(variant.Info.Runtime?.ExecutionProvider);
        Accelerator = tier == HardwareTier.Npu ? Telemetry.NpuName : Telemetry.GpuName;
        License = variant.Info.License ?? "";
        ModelSizeMb = variant.Info.FileSizeMb;

        var firstCompile = tier == HardwareTier.Npu && !SharedModelSettings.Current.NpuCompiledModels.Contains(variant.Id);
        Status = firstCompile
            ? $"Preparing {model.Alias} for this PC's NPU. First time only, 1 to 3 minutes."
            : $"Loading {model.Alias} onto the {Device}{(variant.Info.Cached ? "" : " (downloading first)")}...";
        Raise();

        var service = new FoundryLocalChatService(model, tier);
        // Time the load itself, not the wait for the presenter's GPU approval.
        var watch = Stopwatch.StartNew();
        await service.LoadModelAsync(variant.Id, ct);
        LoadMs = watch.Elapsed.TotalMilliseconds;
        return service;
    }

    /// <summary>A tiny first generation prepares the GPU shaders or NPU graph, so the first slide starts quickly.</summary>
    private async Task WarmUpAsync()
    {
        State = RuntimeState.WarmingUp;
        Status = $"Warming up {ModelAlias} on the {Device}...";
        Raise();
        try
        {
            var sw = Stopwatch.StartNew();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await foreach (var delta in Llm.StreamAsync("Reply with the single word: Ready",
                               new InferenceOptions { MaxTokens = 4, Temperature = 0f, SystemPrompt = "You are a helpful assistant." }, cts.Token))
            {
                if (delta.Text.Length > 0 && WarmupFirstTokenMs == 0)
                    WarmupFirstTokenMs = sw.Elapsed.TotalMilliseconds;
            }
            AppLog.Write($"Warm-up: first token in {WarmupFirstTokenMs:F0} ms");
        }
        catch (Exception ex)
        {
            AppLog.Write($"Warm-up skipped: {ex.Message}");
        }
    }

    private void EnterReplay(string reason)
    {
        Llm = new ReplayOnlyService();
        State = RuntimeState.Replay;
        Device = "Replay";
        ExecutionProvider = "";
        Status = Replay.Count > 0
            ? $"Replay mode: {reason}. Builds use recorded on-device output, labelled REPLAY."
            : $"Replay mode: {reason}. Run a live build once to record on-device output.";
        AppLog.Write(Status);
        Raise();
    }

    public void ReloadReplay()
    {
        Replay = ReplayLibrary.Load();
        Raise();
    }

    public void ReportDownload(float percent)
    {
        State = RuntimeState.Downloading;
        Status = $"Downloading {ModelAlias}: {percent:F0}%";
        Raise();
    }

    /// <summary>
    /// Streams one completion from the on-device model. Throws <see cref="TimeoutException"/> if the first token
    /// does not arrive in time, so the caller can switch to the labelled replay instead of hanging.
    /// </summary>
    public async IAsyncEnumerable<ChatDelta> StreamAsync(string systemPrompt, string userPrompt, int maxTokens, float temperature,
        [EnumeratorCancellation] CancellationToken ct)
    {
        if (!IsModelLoaded)
            throw new InvalidOperationException("No on-device model is loaded.");

        var options = new InferenceOptions { SystemPrompt = systemPrompt, MaxTokens = maxTokens, Temperature = temperature };
        using var watchdog = CancellationTokenSource.CreateLinkedTokenSource(ct);
        watchdog.CancelAfter(TimeSpan.FromSeconds(FirstTokenTimeoutSeconds));

        var sw = Stopwatch.StartNew();
        double firstToken = 0;
        IsGenerating = true;
        LiveTokens = 0;
        // Keep showing the last measured speed until this call has a new one, so tok/s doesn't blink between slides.
        Monitor.ResetPeaks();
        Raise();

        var stream = Llm.StreamAsync(userPrompt, options, watchdog.Token).GetAsyncEnumerator(watchdog.Token);
        try
        {
            while (true)
            {
                bool hasNext;
                try
                {
                    hasNext = await stream.MoveNextAsync();
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested && LiveTokens == 0)
                {
                    throw new TimeoutException($"No first token within {FirstTokenTimeoutSeconds} s");
                }
                if (!hasNext)
                    break;

                var delta = stream.Current;
                if (delta.Text.Length > 0)
                {
                    if (LiveTokens == 0)
                    {
                        firstToken = sw.Elapsed.TotalMilliseconds;
                        LastFirstTokenMs = firstToken;
                        watchdog.CancelAfter(Timeout.InfiniteTimeSpan);
                    }
                    LiveTokens++;
                    SessionOutputTokens++;
                    var gen = Math.Max(0.001, (sw.Elapsed.TotalMilliseconds - firstToken) / 1000.0);
                    if (LiveTokens > 4)
                        LastTokensPerSecond = (LiveTokens - 1) / gen;
                }
                if (delta.PromptTokens is { } p)
                    SessionPromptTokens += p;
                if (delta.CompletionTokens is { } c && c > LiveTokens)
                    SessionOutputTokens += c - LiveTokens;
                yield return delta;
            }
        }
        finally
        {
            try { await stream.DisposeAsync(); } catch (OperationCanceledException) { }
            IsGenerating = false;
            Telemetry.RecordInference(ModelId, Device, sw.Elapsed.TotalMilliseconds, LiveTokens, LastTokensPerSecond, firstToken);
            Raise();
        }
    }

    public static string FriendlyProvider(string? ep) => ep switch
    {
        null or "" => "",
        var e when e.Contains("WebGpu", StringComparison.OrdinalIgnoreCase) => "WebGPU",
        var e when e.Contains("OpenVINO", StringComparison.OrdinalIgnoreCase) => "OpenVINO",
        var e when e.Contains("QNN", StringComparison.OrdinalIgnoreCase) => "QNN",
        var e when e.Contains("VitisAI", StringComparison.OrdinalIgnoreCase) => "Vitis AI",
        var e when e.Contains("TensorRT", StringComparison.OrdinalIgnoreCase) || e.Contains("TRTRTX", StringComparison.OrdinalIgnoreCase) => "TensorRT-RTX",
        var e when e.Contains("CUDA", StringComparison.OrdinalIgnoreCase) => "CUDA",
        var e when e.Contains("Dml", StringComparison.OrdinalIgnoreCase) => "DirectML",
        var e => e.Replace("ExecutionProvider", "")
    };

    /// <summary>Hard-link any models the Foundry Local CLI already downloaded, before the catalog is read.</summary>
    private static void MirrorFoundryCliModels()
    {
        try
        {
            if (!Directory.Exists(AppPaths.FoundryCliCache))
                return;
            foreach (var publisher in Directory.EnumerateDirectories(AppPaths.FoundryCliCache))
                foreach (var model in Directory.EnumerateDirectories(publisher))
                {
                    var folder = Path.GetFileName(model);
                    var dash = folder.LastIndexOf('-');
                    if (dash > 0)
                        ModelCacheManager.TryMirrorFromFoundryCli(folder[..dash] + ":" + folder[(dash + 1)..]);
                }
        }
        catch (Exception ex)
        {
            AppLog.Write($"Model mirror scan failed: {ex.Message}");
        }
    }

    public void Raise() => Changed?.Invoke();
}
