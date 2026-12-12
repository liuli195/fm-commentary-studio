using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace FmAiCommentary;

internal sealed class RepetitionStore
{
    private const long MaxHistoryBytes = 16 * 1024 * 1024;
    private readonly string directory;

    internal RepetitionStore(string directory) => this.directory = directory;

    internal RepetitionState Read(string libraryIdentity) => TryRead(libraryIdentity, out var state) ? state : null;

    internal bool TryRead(string libraryIdentity, out RepetitionState result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(libraryIdentity))
            return true;
        try
        {
            using var file = File.OpenRead(PathFor(libraryIdentity));
            if (file.Length > MaxHistoryBytes)
                return false;
            var state = JsonSerializer.Deserialize<RepetitionState>(file);
            if (state != null && (state.Matches != null || state.SentenceMatches != null) && state.RotationMatches != null &&
                (state.Totals == null || state.Totals.All(item => item != null && item.Play.IsBody &&
                    ValidPlay(item.Play) && !item.Play.Position.StartsWith("live/", StringComparison.Ordinal) &&
                    item.Matches > 0 && item.Matches <= item.LastMatch && item.LastMatch <= state.FinishedTotal &&
                    item.LastOrder > 0 && item.QualifiedOrder >= 0 &&
                    (item.LegacyEntries == null || item.LegacyEntries.Count <= item.Matches &&
                        item.LegacyEntries.All(entry => entry.Key > 0 && entry.Key <= item.LastMatch &&
                            entry.Value > 0 && entry.Value <= item.LastOrder)))) &&
                ValidMatches(state.Matches, state.FinishedTotal) && ValidMatches(state.SentenceMatches, state.FinishedTotal) &&
                (state.PendingDemand == null || state.PendingDemand.All(pair => BaseVoiceLine.IsLegacyPosition(pair.Key) ||
                    !string.IsNullOrWhiteSpace(pair.Key) && pair.Value != null && pair.Value.Count > 0 &&
                    pair.Value.Inventory != null && pair.Value.Inventory.All(sentence => !string.IsNullOrWhiteSpace(sentence)))))
            {
                var matches = state.Matches ?? Array.Empty<RepetitionPlay[]>();
                if (state.SentenceMatches is { } sentences)
                {
                    // Both older windows end at FinishedTotal. Keep any earlier matches and prefer
                    // the sentence window for their common suffix.
                    matches = matches.Take(Math.Max(0, matches.Length - sentences.Length)).Concat(sentences).ToArray();
                }
                result = state with
                {
                    Matches = matches.Select(match => match.Where(play => !BaseVoiceLine.IsLegacyPosition(play.Position)).ToArray()).ToArray(),
                    SentenceMatches = null,
                    Totals = state.Totals?.Where(item => !BaseVoiceLine.IsLegacyPosition(item.Play.Position)).ToArray(),
                    PendingDemand = state.PendingDemand?.Where(pair => !BaseVoiceLine.IsLegacyPosition(pair.Key))
                        .ToDictionary(pair => pair.Key, pair => pair.Value),
                };
            }
            return result != null;
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    internal void Write(string libraryIdentity, RepetitionState state)
    {
        if (string.IsNullOrWhiteSpace(libraryIdentity))
            return;
        Directory.CreateDirectory(directory);
        var path = PathFor(libraryIdentity);
        var pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, state);
                if (file.Length > MaxHistoryBytes)
                    throw new IOException("解说统计文件过大。");
            }
            File.Move(pending, path, overwrite: true);
        }
        finally
        {
            File.Delete(pending);
        }
    }

    private string PathFor(string identity) => Path.Combine(directory, BaseVoiceCache.VoiceKey(identity) + ".json");

    private static bool ValidMatches(RepetitionPlay[][] matches, long finishedTotal) =>
        finishedTotal >= (matches?.Length ?? 0) && (matches == null || matches.All(match => match != null && match.All(ValidPlay)));

    private static bool ValidPlay(RepetitionPlay play) => BaseVoiceLine.IsLegacyPosition(play.Position) ||
        !string.IsNullOrWhiteSpace(play.Position) && !string.IsNullOrWhiteSpace(play.Statement);
}
