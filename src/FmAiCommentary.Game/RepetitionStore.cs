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
            result = state != null && state.Matches != null && state.Appearances != null && state.RotationMatches != null &&
                state.FinishedTotal >= state.Matches.Length && state.Matches.All(match => match != null && match.All(ValidPlay)) &&
                (state.SentenceMatches == null || state.SentenceMatches.All(match => match != null && match.All(ValidPlay))) &&
                (state.PendingDemand == null || state.PendingDemand.All(pair => !string.IsNullOrWhiteSpace(pair.Key) &&
                    pair.Value != null && pair.Value.Count > 0 && pair.Value.Inventory != null &&
                    pair.Value.Inventory.All(sentence => !string.IsNullOrWhiteSpace(sentence)))) &&
                state.Appearances.Values.All(history => history != null && history.All(play => !play.HasValue || ValidPlay(play.Value)))
                ? state : null;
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

    private static bool ValidPlay(RepetitionPlay play) => !string.IsNullOrWhiteSpace(play.Position) &&
        !string.IsNullOrWhiteSpace(play.Statement) && !play.Position.StartsWith("names/", StringComparison.Ordinal);
}
