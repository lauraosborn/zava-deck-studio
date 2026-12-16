namespace ZavaDeckStudio.Services;

/// <summary>
/// Surface AI Factory: GPU fallback consent. Local AI is NPU-first; the GPU is only used after the presenter
/// explicitly approves it. The app never defaults to the GPU silently. A remembered "yes" only applies to the
/// model it was given for, and only when the presenter ticked "remember my choice".
/// </summary>
public interface IGpuFallbackConsentService
{
    Task<bool> RequestGpuFallbackConsentAsync(string modelName, string reason, CancellationToken cancellationToken = default);
}

public sealed class GpuFallbackConsentService : IGpuFallbackConsentService
{
    /// <summary>The window assigns a ContentDialog here: (model, reason) => (approved, remember).</summary>
    public Func<string, string, CancellationToken, Task<(bool Approved, bool Remember)>>? ConsentPrompt { get; set; }

    /// <summary>Set by the headless warm-up when the presenter passes --allow-gpu on the command line.</summary>
    public bool PreApproved { get; set; }

    public string LastDecision { get; private set; } = "not asked";

    public async Task<bool> RequestGpuFallbackConsentAsync(string modelName, string reason, CancellationToken cancellationToken = default)
    {
        if (PreApproved)
        {
            LastDecision = "approved on the command line (--allow-gpu)";
            return true;
        }
        if (UserSettings.Current.RememberedGpuConsent.Contains(modelName, StringComparer.OrdinalIgnoreCase))
        {
            LastDecision = "approved earlier (remembered for this model on this PC)";
            return true;
        }
        if (ConsentPrompt is null)
        {
            LastDecision = "declined (no way to ask)";
            return false;
        }

        try
        {
            var (approved, remember) = await ConsentPrompt(modelName, reason, cancellationToken);
            if (approved && remember)
            {
                UserSettings.Current.RememberedGpuConsent.Add(modelName);
                UserSettings.Current.Save();
            }
            LastDecision = approved ? (remember ? "approved and remembered" : "approved for this session") : "declined";
            return approved;
        }
        catch (Exception ex)
        {
            AppLog.Write($"GPU consent prompt failed: {ex.Message}");
            LastDecision = "declined (prompt failed)";
            return false;
        }
    }

    public static void Forget()
    {
        UserSettings.Current.RememberedGpuConsent.Clear();
        UserSettings.Current.Save();
    }
}

/// <summary>Estimates whether a model fits the NPU. It never makes the fallback decision itself.</summary>
public sealed class HardwareCapabilityService
{
    public int NpuMemoryBudgetMb { get; set; } = 4096;

    public bool FitsOnNpu(int? footprintMb) => footprintMb is null || footprintMb.Value <= NpuMemoryBudgetMb;

    public string DescribeShortfall(string modelId, int? footprintMb) => footprintMb is null
        ? $"'{modelId}' size is unknown"
        : $"'{modelId}' needs about {footprintMb} MB, more than the {NpuMemoryBudgetMb} MB NPU budget";
}

/// <summary>
/// Enforces the inference hierarchy: 1. NPU, always attempted first. 2. GPU, only after explicit consent.
/// 3. Labelled replay. 4. Error, surfaced only if replay itself is unavailable.
/// </summary>
public sealed class InferenceHardwareSelector
{
    private readonly HardwareCapabilityService _capability;
    private readonly IGpuFallbackConsentService _consent;
    private readonly NpuTelemetryService _telemetry;

    public InferenceHardwareSelector(HardwareCapabilityService capability, IGpuFallbackConsentService consent, NpuTelemetryService telemetry)
    {
        _capability = capability;
        _consent = consent;
        _telemetry = telemetry;
    }

    public string LastNpuOutcome { get; private set; } = "";

    public async Task<IInferenceService> SelectAsync(
        string modelAlias,
        Func<CancellationToken, Task<IInferenceService>> npuFactory,
        Func<CancellationToken, Task<IInferenceService>> gpuFactory,
        int? footprintMb = null,
        CancellationToken cancellationToken = default)
    {
        await _telemetry.DetectNpuAsync();
        string reason;

        if (_telemetry.NpuDetected && _telemetry.NpuAccessible)
        {
            try
            {
                var npu = await npuFactory(cancellationToken);
                if (npu.IsReady)
                {
                    LastNpuOutcome = $"{modelAlias} is running on the NPU";
                    return npu;
                }
                reason = "the NPU could not load it";
            }
            catch (Exception ex)
            {
                AppLog.Write($"NPU load failed for {modelAlias}: {ex.Message}");
                reason = ex.Message.Contains("No NPU build", StringComparison.OrdinalIgnoreCase)
                    ? "there is no NPU build of this model for this PC"
                    : _capability.FitsOnNpu(footprintMb) ? "the NPU failed to load the model" : _capability.DescribeShortfall(modelAlias, footprintMb);
            }
        }
        else
        {
            reason = "this PC has no NPU that Foundry Local can use";
        }
        LastNpuOutcome = reason;

        if (await _consent.RequestGpuFallbackConsentAsync(modelAlias, reason, cancellationToken))
        {
            try
            {
                var gpu = await gpuFactory(cancellationToken);
                if (gpu.IsReady)
                    return gpu;
            }
            catch (Exception ex)
            {
                AppLog.Write($"GPU fallback failed for {modelAlias}: {ex.Message}");
            }
        }

        return new ReplayOnlyService();
    }
}
