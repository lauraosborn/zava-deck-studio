using ZavaDeckStudio.Core.Deck;

namespace ZavaDeckStudio.Core.Engine;

/// <summary>One streamed piece of model output. One chunk is roughly one token.</summary>
public sealed record EngineChunk(
    string Text,
    bool IsReplay = false,
    int? PromptTokens = null,
    int? CompletionTokens = null,
    string? Note = null);

/// <summary>
/// The on-device text engine the deck builder talks to. The app implements it with the Foundry Local SDK
/// (in-process, no network); tests implement it with canned replies.
/// </summary>
public interface ILocalTextEngine
{
    EngineDescriptor Describe();

    IAsyncEnumerable<EngineChunk> StreamAsync(EngineCall call, CancellationToken cancellationToken);
}
