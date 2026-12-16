using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using ZavaDeckStudio.Core.Deck;
using ZavaDeckStudio.Core.Engine;

namespace ZavaDeckStudio.Services;

/// <summary>
/// Connects the deck builder to the on-device model. Live calls stream from Foundry Local and are recorded
/// for the replay safety net; if the model is unavailable, stalls or the presenter forces replay, the call is
/// answered from a recording made on this device and every chunk is marked as replay.
/// </summary>
public sealed partial class DeckEngine : ILocalTextEngine
{
    private readonly LocalAiRuntime _runtime;
    private ReplayRecording? _recording;
    private ReplayRecording? _replaySource;
    private bool _anyReplay;

    public DeckEngine(LocalAiRuntime runtime) => _runtime = runtime;

    /// <summary>The recording used when any call in this build was replayed (for the REPLAY label).</summary>
    public ReplayRecording? ReplaySource { get; private set; }

    public string? LastNote { get; private set; }

    public void BeginBuild(DeckRequest request)
    {
        _anyReplay = false;
        ReplaySource = null;
        LastNote = null;
        _replaySource = _runtime.Replay.FindRecording(request);
        _recording = new ReplayRecording
        {
            Fingerprint = ReplayLibrary.Fingerprint(request),
            Topic = request.Topic.Trim(),
            SlideCount = request.ClampedSlideCount,
            Audience = request.Audience.ToString(),
            Detail = request.Detail.ToString(),
            Notes = request.Notes.ToString(),
            Model = _runtime.ModelAlias,
            ModelId = _runtime.ModelId,
            Device = _runtime.Device,
            Accelerator = _runtime.Accelerator,
            ExecutionProvider = _runtime.ExecutionProvider,
            RecordedAt = DateTime.UtcNow
        };
    }

    /// <summary>Saves the live build as a recording, but only when every call ran live.</summary>
    public void CompleteBuild(bool success)
    {
        if (success && !_anyReplay && _recording is { Calls.Count: > 0 } recording)
        {
            _runtime.Replay.Save(recording);
            AppLog.Write($"Recorded live build for replay: {recording.Topic} ({recording.Calls.Count} calls)");
        }
        _recording = null;
    }

    public EngineDescriptor Describe() => new()
    {
        Runtime = "Foundry Local",
        ModelAlias = _runtime.IsLive ? _runtime.ModelAlias : (_replaySource?.Model ?? _runtime.ModelAlias),
        ModelId = _runtime.IsLive ? _runtime.ModelId : (_replaySource?.ModelId ?? _runtime.ModelId),
        Device = _runtime.IsLive ? _runtime.Device : "Replay",
        Accelerator = _runtime.IsLive ? _runtime.Accelerator : (_replaySource?.Accelerator ?? _runtime.Accelerator),
        ExecutionProvider = _runtime.IsLive ? _runtime.ExecutionProvider : (_replaySource?.ExecutionProvider ?? ""),
        IsReplay = !_runtime.IsLive
    };

    public async IAsyncEnumerable<EngineChunk> StreamAsync(EngineCall call, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        string? fallbackNote = null;
        if (_runtime.IsLive)
        {
            var text = new StringBuilder();
            var tokens = 0;
            int? promptTokens = null, completionTokens = null;
            var started = DateTime.UtcNow;
            var stream = _runtime.StreamAsync(call.SystemPrompt, call.UserPrompt, call.MaxTokens, call.Temperature, cancellationToken)
                .GetAsyncEnumerator(cancellationToken);
            try
            {
                while (true)
                {
                    bool hasNext;
                    try
                    {
                        hasNext = await stream.MoveNextAsync();
                    }
                    catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                    {
                        AppLog.Write($"Live call {call.Key} failed after {tokens} tokens: {ex.Message}");
                        // Mid-stream failures keep the partial reply; the builder retries or composes the slide.
                        if (tokens == 0)
                            fallbackNote = ex is TimeoutException
                                ? $"{ex.Message}; used a recorded on-device reply instead"
                                : "Live generation failed; used a recorded on-device reply instead";
                        break;
                    }
                    if (!hasNext)
                        break;

                    var delta = stream.Current;
                    promptTokens = delta.PromptTokens ?? promptTokens;
                    completionTokens = delta.CompletionTokens ?? completionTokens;
                    if (delta.Text.Length == 0)
                        continue;
                    tokens++;
                    text.Append(delta.Text);
                    yield return new EngineChunk(delta.Text);

                    if (IsLooping(text))
                    {
                        AppLog.Write($"Repetition guard stopped {call.Key}.");
                        break;
                    }
                }
            }
            finally
            {
                await stream.DisposeAsync();
            }

            if (fallbackNote is null)
            {
                if (promptTokens is not null || completionTokens is not null)
                    yield return new EngineChunk("", PromptTokens: promptTokens, CompletionTokens: completionTokens);
                if (_recording is not null)
                {
                    var seconds = Math.Max(0.1, (DateTime.UtcNow - started).TotalSeconds);
                    _recording.Calls[call.Key] = new RecordedCall { Text = text.ToString(), Tokens = completionTokens ?? tokens, TokensPerSecond = Math.Round(tokens / seconds, 1) };
                }
                yield break;
            }
        }

        // ---- Labelled replay
        _anyReplay = true;
        var found = _runtime.Replay.Find(call, _replaySource);
        LastNote = fallbackNote ?? (_runtime.ForceReplay ? "Replay switched on by the presenter" : "No on-device model is loaded");
        if (found is not { } hit)
        {
            LastNote += "; no recording for this slide, so it is composed from the outline";
            yield break;
        }
        ReplaySource ??= hit.Recording;
        var delay = TimeSpan.FromMilliseconds(Math.Clamp(1000.0 / Math.Max(15, hit.Call.TokensPerSecond * 1.6), 12, 45));
        var first = true;
        foreach (var piece in Pieces(hit.Call.Text))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(delay, cancellationToken);
            yield return new EngineChunk(piece, IsReplay: true, Note: first ? LastNote : null);
            first = false;
        }
    }

    /// <summary>Splits recorded text into token-sized pieces so the replay streams like the live model did.</summary>
    private static IEnumerable<string> Pieces(string text) => TokenRegex().Matches(text).Select(m => m.Value);

    [GeneratedRegex(@"\s*[\p{L}\p{N}']{1,6}|\s*[^\s\p{L}\p{N}]|\s+")]
    private static partial Regex TokenRegex();

    /// <summary>Small models can loop; stop if the last stretch of text has already appeared twice.</summary>
    private static bool IsLooping(StringBuilder generated)
    {
        if (generated.Length < 240)
            return false;
        var text = new string(generated.ToString().Where(c => !char.IsDigit(c)).ToArray());
        var tail = text[^48..];
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(tail, index, StringComparison.Ordinal)) >= 0)
        {
            if (++count >= 3)
                return true;
            index++;
        }
        return false;
    }
}
