using System.Globalization;
using ZavaDeckStudio.Core.Deck;
using ZavaDeckStudio.Core.Engine;

namespace ZavaDeckStudio.Services;

/// <summary>One model reply recorded during a live on-device build.</summary>
public sealed class RecordedCall
{
    public string Text { get; set; } = "";
    public int Tokens { get; set; }
    public double TokensPerSecond { get; set; }
}

/// <summary>A complete live build, recorded so it can be replayed (always labelled REPLAY) if the model is unavailable.</summary>
public sealed class ReplayRecording
{
    public string Fingerprint { get; set; } = "";
    public string Topic { get; set; } = "";
    public int SlideCount { get; set; }
    public string Audience { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Notes { get; set; } = "";
    public string Model { get; set; } = "";
    public string ModelId { get; set; } = "";
    public string Device { get; set; } = "";
    public string Accelerator { get; set; } = "";
    public string ExecutionProvider { get; set; } = "";
    public DateTime RecordedAt { get; set; }
    public Dictionary<string, RecordedCall> Calls { get; set; } = new(StringComparer.Ordinal);

    public string Label => $"Recorded on this PC's {Device} with {Model}, {RecordedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("en-GB"))}";
}

public sealed class ReplayFile
{
    public List<ReplayRecording> Recordings { get; set; } = new();
}

/// <summary>
/// The replay safety net. Recordings shipped with the app (Assets\replay.json, recorded on this device) are
/// merged with recordings made by this PC's live builds. Replayed text is never presented as live.
/// </summary>
public sealed class ReplayLibrary
{
    private const int MaxUserRecordings = 12;
    private readonly List<ReplayRecording> _bundled;
    private readonly ReplayFile _user;

    private ReplayLibrary(List<ReplayRecording> bundled, ReplayFile user)
    {
        _bundled = bundled;
        _user = user;
    }

    public static ReplayLibrary Load() =>
        new(Json.Load<ReplayFile>(AppPaths.BundledReplay).Recordings, Json.Load<ReplayFile>(AppPaths.UserReplay));

    /// <summary>This PC's own recordings first; a bundled recording is hidden when a newer local one has the same brief.</summary>
    public IEnumerable<ReplayRecording> All =>
        _user.Recordings.Concat(_bundled.Where(b => _user.Recordings.All(u => u.Fingerprint != b.Fingerprint)));

    public int Count => All.Count();

    public static string Fingerprint(DeckRequest r) =>
        $"{Normalise(r.Topic)}|{r.ClampedSlideCount}|{r.Audience}|{r.Detail}|{r.Notes}|{r.IncludeLocalAiAppendix}";

    public static string Normalise(string text) =>
        new string((text ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    public bool HasExact(DeckRequest request)
    {
        var fp = Fingerprint(request);
        return All.Any(r => r.Fingerprint == fp);
    }

    public ReplayRecording? FindRecording(DeckRequest request)
    {
        var fp = Fingerprint(request);
        var topic = Normalise(request.Topic);
        return All.FirstOrDefault(r => r.Fingerprint == fp)
               ?? All.FirstOrDefault(r => Normalise(r.Topic) == topic && r.SlideCount == request.ClampedSlideCount)
               ?? All.FirstOrDefault(r => r.SlideCount == request.ClampedSlideCount && r.Audience == request.Audience.ToString())
               ?? All.FirstOrDefault(r => r.SlideCount == request.ClampedSlideCount)
               ?? All.FirstOrDefault();
    }

    /// <summary>Finds recorded text for a call: the preferred recording first, then any recording with the same key or slide type.</summary>
    public (RecordedCall Call, ReplayRecording Recording)? Find(EngineCall call, ReplayRecording? preferred)
    {
        if (preferred is not null && preferred.Calls.TryGetValue(call.Key, out var exact))
            return (exact, preferred);
        foreach (var r in All)
            if (r.Calls.TryGetValue(call.Key, out var same))
                return (same, r);

        var kind = call.Key.Split(':').ElementAtOrDefault(2);
        if (kind is null)
            return null;
        var candidates = (preferred is null ? All : new[] { preferred }.Concat(All))
            .SelectMany(r => r.Calls.Where(c => c.Key.EndsWith(":" + kind, StringComparison.Ordinal)).Select(c => (c.Value, r)));
        foreach (var (value, r) in candidates)
            return (value, r);
        return null;
    }

    public void Save(ReplayRecording recording)
    {
        _user.Recordings.RemoveAll(r => r.Fingerprint == recording.Fingerprint);
        _user.Recordings.Insert(0, recording);
        if (_user.Recordings.Count > MaxUserRecordings)
            _user.Recordings.RemoveRange(MaxUserRecordings, _user.Recordings.Count - MaxUserRecordings);
        Json.Save(AppPaths.UserReplay, _user);
    }
}
