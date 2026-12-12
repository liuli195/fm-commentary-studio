using System;
using System.Collections.Generic;
using System.Linq;

namespace FmAiCommentary;

internal readonly record struct MissingRecording(string VoiceKey, CommentaryScene Scene, string Position, int Encounters,
    bool HasFallback = false, Guid? MatchId = null, CalloutRole? Callout = null);

internal sealed class MissingAudio
{
    private readonly Dictionary<(string Voice, string Position), MissingRecording> entries = new();

    internal IReadOnlyCollection<MissingRecording> Entries => entries.Values;

    internal bool RecordCallout(string voiceKey, CommentaryCue cue, RecordingCatalog catalog, Guid? matchId)
    {
        if (cue.Actor == null || cue.ReplayOf != null ||
            CalloutScript.Role(cue.RecordingScene ?? cue.Scene, Position(cue)) is not { } role ||
            catalog.HasCallout(cue, role)) return false;
        return Record(voiceKey, cue, true, matchId, role);
    }

    internal MissingRecording? Next(string voiceKey, Func<string, bool> allowed = null) => entries.Values
        .Where(entry => !MatchIntroduction.IsLineupScene(entry.Scene) && entry.VoiceKey == voiceKey && (allowed == null || allowed(entry.Position)))
        .OrderBy(entry => entry.HasFallback)
        .ThenByDescending(entry => MatchCommentary.Priority(entry.Scene) >= 85)
        .ThenByDescending(entry => entry.Encounters).ThenBy(entry => entry.Position, StringComparer.Ordinal)
        .Select(entry => (MissingRecording?)entry).FirstOrDefault();

    internal bool Complete(MissingRecording entry) => Complete(entry.VoiceKey, entry.Position);

    internal bool Complete(string voiceKey, string position, Recording recording = null)
    {
        var key = (voiceKey, position);
        if (!entries.TryGetValue(key, out var entry)) return false;
        if (entry.Callout is { } role && (recording == null ||
            new RecordingSelection(recording, position) { Scene = entry.Scene }.Subject != role)) return false;
        return entries.Remove(key);
    }

    internal static bool UsesExistingRecordingOnly(string position) =>
        position.StartsWith("addedtime/minutes", StringComparison.OrdinalIgnoreCase);

    internal static string Position(CommentaryCue cue)
    {
        var position = cue.AudioPosition ?? RecordingCatalog.DefaultPosition(cue.Scene);
        return UsesExistingRecordingOnly(position) ? RecordingCatalog.DefaultPosition(cue.Scene) : position;
    }

    internal bool Record(string voiceKey, CommentaryCue cue, bool hasFallback = false, Guid? matchId = null,
        CalloutRole? callout = null)
    {
        if (string.IsNullOrEmpty(voiceKey))
            return false;
        var position = Position(cue);
        if (BaseVoiceLine.IsLegacyPosition(position))
            return false;
        if (!hasFallback && cue.Actor != null && cue.ReplayOf == null)
            callout = CalloutScript.Role(cue.RecordingScene ?? cue.Scene, position);
        var key = (voiceKey, position);
        if (entries.TryGetValue(key, out var existing))
        {
            entries[key] = existing with { Encounters = existing.Encounters + 1, HasFallback = hasFallback,
                Callout = existing.Callout ?? callout,
                MatchId = existing.MatchId == matchId ? matchId : null };
            return false;
        }
        var scene = callout.HasValue ? cue.RecordingScene ?? cue.Scene : cue.Scene;
        entries.Add(key, new MissingRecording(voiceKey, scene, position, 1, hasFallback, matchId, callout));
        return true;
    }
}
