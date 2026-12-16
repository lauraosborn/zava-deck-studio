namespace ZavaDeckStudio.Services;

/// <summary>
/// Which processor is actually serving inference. Surface AI Factory rule: the NPU is always attempted
/// first. The GPU is an explicit, presenter-approved fallback, never a silent default. Replay is the final
/// fallback, and it is always labelled.
/// </summary>
public enum HardwareTier
{
    Npu,
    Gpu,
    MockDemo
}

/// <summary>One streamed piece of model output. Usage arrives with the final piece when the runtime reports it.</summary>
public sealed record ChatDelta(string Text, int? PromptTokens = null, int? CompletionTokens = null);

public record InferenceOptions
{
    public int MaxTokens { get; init; } = 512;
    public float Temperature { get; init; } = 0.5f;
    public string SystemPrompt { get; init; } = string.Empty;
}

/// <summary>Model-agnostic inference service. Swap models or runtimes without changing app logic.</summary>
public interface IInferenceService
{
    string ModelName { get; }
    bool IsReady { get; }
    bool IsNpuActive { get; }

    /// <summary>Only ever true after the presenter approved the GPU through <see cref="IGpuFallbackConsentService"/>.</summary>
    bool IsGpuActive { get; }

    HardwareTier ActiveTier { get; }

    IAsyncEnumerable<ChatDelta> StreamAsync(string prompt, InferenceOptions? options = null, CancellationToken cancellationToken = default);

    Task LoadModelAsync(string modelId, CancellationToken cancellationToken = default);
}

/// <summary>Placeholder used before a model is loaded, or when neither the NPU nor an approved GPU is available.</summary>
public sealed class ReplayOnlyService : IInferenceService
{
    public string ModelName => "replay";
    public bool IsReady => false;
    public bool IsNpuActive => false;
    public bool IsGpuActive => false;
    public HardwareTier ActiveTier => HardwareTier.MockDemo;

    public IAsyncEnumerable<ChatDelta> StreamAsync(string prompt, InferenceOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No on-device model is loaded; the labelled replay is used instead.");

    public Task LoadModelAsync(string modelId, CancellationToken cancellationToken = default) => Task.CompletedTask;
}
