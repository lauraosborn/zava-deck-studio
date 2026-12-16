using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Betalgo.Ranul.OpenAI.ObjectModels.RequestModels;
using Microsoft.AI.Foundry.Local;

namespace ZavaDeckStudio.Services;

/// <summary>
/// IInferenceService backed by the Foundry Local SDK, running in-process on this device.
/// No REST endpoint, no network: the model is loaded and executed locally.
/// </summary>
public sealed class FoundryLocalChatService : IInferenceService
{
    private readonly IModel _model;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private OpenAIChatClient? _chat;

    public FoundryLocalChatService(IModel model, HardwareTier tier)
    {
        _model = model;
        ActiveTier = tier;
    }

    public string ModelName => _model.Alias;
    public string ModelId => _model.Id;
    public bool IsReady { get; private set; }
    public bool IsNpuActive => ActiveTier == HardwareTier.Npu && IsReady;
    public bool IsGpuActive => ActiveTier == HardwareTier.Gpu && IsReady;
    public HardwareTier ActiveTier { get; }

    public async Task LoadModelAsync(string modelId, CancellationToken cancellationToken = default)
    {
        if (!await _model.IsCachedAsync(cancellationToken))
        {
            if (!ModelCacheManager.TryMirrorFromFoundryCli(_model.Id))
                await _model.DownloadAsync(p => LocalAiRuntime.Instance.ReportDownload(p), cancellationToken);
        }

        if (ActiveTier == HardwareTier.Npu)
            ModelCacheManager.EnableOpenVinoCompiledCache(await _model.GetPathAsync(cancellationToken));

        await _model.LoadAsync(cancellationToken);
        _chat = await _model.GetChatClientAsync(cancellationToken);
        IsReady = true;
    }

    public async Task UnloadAsync()
    {
        IsReady = false;
        _chat = null;
        await _model.UnloadAsync();
    }

    public async IAsyncEnumerable<ChatDelta> StreamAsync(
        string prompt,
        InferenceOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (_chat is null)
            throw new InvalidOperationException("Model is not loaded.");

        options ??= new InferenceOptions();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _chat.Settings.MaxTokens = options.MaxTokens;
            _chat.Settings.Temperature = options.Temperature;

            var messages = new List<ChatMessage>();
            if (!string.IsNullOrWhiteSpace(options.SystemPrompt))
                messages.Add(ChatMessage.FromSystem(options.SystemPrompt));
            messages.Add(ChatMessage.FromUser(prompt));

            int? promptTokens = null, completionTokens = null;
            await foreach (var chunk in _chat.CompleteChatStreamingAsync(messages, cancellationToken))
            {
                if (chunk.Usage is { } usage)
                {
                    promptTokens = usage.PromptTokens;
                    completionTokens = usage.CompletionTokens;
                }
                var text = chunk.Choices?.FirstOrDefault()?.Delta?.Content;
                if (!string.IsNullOrEmpty(text))
                    yield return new ChatDelta(text);
            }
            // Exact counts from the runtime, reported once at the end.
            if (promptTokens is not null || completionTokens is not null)
                yield return new ChatDelta("", promptTokens, completionTokens);
        }
        finally
        {
            _gate.Release();
        }
    }
}

/// <summary>
/// Manages the shared Foundry Local model cache. Models already downloaded by the Foundry Local CLI are
/// mirrored with NTFS hard links, so nothing is downloaded or copied twice; OpenVINO's compiled-model cache
/// is enabled for NPU models so the first-time compile happens once per device.
/// </summary>
public static class ModelCacheManager
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    private static readonly HashSet<string> CopyInsteadOfLink = new(StringComparer.OrdinalIgnoreCase) { "genai_config.json", "inference_model.json" };

    public static bool TryMirrorFromFoundryCli(string modelId)
    {
        try
        {
            var source = AppPaths.FoundryCliCache;
            if (!Directory.Exists(source))
                return false;

            var folderName = modelId.Replace(':', '-');
            foreach (var publisherDir in Directory.EnumerateDirectories(source))
            {
                var modelDir = Path.Combine(publisherDir, folderName);
                if (!Directory.Exists(modelDir))
                    continue;

                var destDir = Path.Combine(AppPaths.Models, Path.GetFileName(publisherDir), folderName);
                foreach (var file in Directory.EnumerateFiles(modelDir, "*", SearchOption.AllDirectories))
                {
                    var target = Path.Combine(destDir, Path.GetRelativePath(modelDir, file));
                    if (File.Exists(target))
                        continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    if (CopyInsteadOfLink.Contains(Path.GetFileName(file)) || !CreateHardLink(target, file, IntPtr.Zero))
                        File.Copy(file, target);
                }

                foreach (var meta in Directory.EnumerateFiles(source, "*.json"))
                {
                    var target = Path.Combine(AppPaths.Models, Path.GetFileName(meta));
                    if (!File.Exists(target))
                        File.Copy(meta, target);
                }

                AppLog.Write($"Mirrored {modelId} from the Foundry Local CLI cache.");
                return true;
            }
        }
        catch (Exception ex)
        {
            AppLog.Write($"Mirror failed for {modelId}: {ex.Message}");
        }
        return false;
    }

    /// <summary>Adds OpenVINO cache_dir to genai_config.json (rewritten, never edited in place, so hard links are safe).</summary>
    public static void EnableOpenVinoCompiledCache(string? modelPath)
    {
        if (string.IsNullOrEmpty(modelPath))
            return;
        try
        {
            var root = File.Exists(modelPath) ? Path.GetDirectoryName(modelPath)! : modelPath;
            if (!Directory.Exists(root))
                return;
            foreach (var config in Directory.EnumerateFiles(root, "genai_config.json", SearchOption.AllDirectories))
            {
                var raw = File.ReadAllText(config);
                var node = JsonNode.Parse(raw);
                var changed = raw.Contains("\\u00", StringComparison.Ordinal);
                if (node?["model"]?["decoder"]?["session_options"]?["provider_options"] is not JsonArray providers)
                    continue;
                foreach (var provider in providers)
                {
                    if (provider?["OpenVINO"] is JsonObject ov && ov["cache_dir"]?.GetValue<string>() != AppPaths.OpenVinoCache)
                    {
                        ov["cache_dir"] = AppPaths.OpenVinoCache;
                        changed = true;
                    }
                }
                if (!changed)
                    continue;
                var text = node!.ToJsonString(new System.Text.Json.JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
                File.Delete(config);
                File.WriteAllText(config, text);
            }
        }
        catch (Exception ex)
        {
            AppLog.Write($"Could not enable the OpenVINO cache: {ex.Message}");
        }
    }
}
