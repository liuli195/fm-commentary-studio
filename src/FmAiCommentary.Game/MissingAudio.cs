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
    internal long Revision { get; private set; }

    internal HashSet<string> PendingPositions(string voiceKey) => entries.Keys
        .Where(key => key.Voice == voiceKey).Select(key => key.Position).ToHashSet(StringComparer.OrdinalIgnoreCase);

    internal static CalloutRole? CalloutFor(CommentaryCue cue)
    {
        var scene = cue.RecordingScene ?? cue.Scene;
        if (cue.Actor == null || cue.ReplayOf != null ||
            cue.ShootoutKick.HasValue && scene == CommentaryScene.ShootoutMatchPoint) return null;
        var role = CalloutScript.Role(scene, Position(cue));
        if (role == CalloutRole.Scorer && cue.Actor.Value.Role != CalloutRole.Scorer) return null;
        return role;
    }

    internal bool RecordCallout(string voiceKey, CommentaryCue cue, RecordingCatalog catalog, Guid? matchId,
        MatchDiagnostics diagnostics = null, double now = 0, RecordingSelection selection = null, string shortagePosition = null)
    {
        if (CalloutFor(cue) is not { } role || shortagePosition == Position(cue) ||
            catalog.HasCallout(cue, role, selection?.Position) ||
            cue.DedicatedMissing && entries.ContainsKey((voiceKey, Position(cue)))) return false;
        return Record(voiceKey, cue, true, matchId, role, diagnostics, now);
    }

    internal MissingRecording? Next(string voiceKey, Func<string, bool> allowed = null,
        Func<MissingRecording, bool> eligible = null) => entries.Values
        .Where(entry => !MatchIntroduction.IsLineupScene(entry.Scene) && entry.VoiceKey == voiceKey && (allowed == null || allowed(entry.Position)))
        .Where(entry => eligible == null || eligible(entry))
        .OrderBy(entry => entry.HasFallback)
        .ThenByDescending(entry => MatchCommentary.Priority(entry.Scene) >= 85)
        .ThenByDescending(entry => entry.Encounters).ThenBy(entry => entry.Position, StringComparer.Ordinal)
        .Select(entry => (MissingRecording?)entry).FirstOrDefault();

    internal bool TryGet(string voiceKey, string position, out MissingRecording entry) =>
        entries.TryGetValue((voiceKey, position), out entry);

    internal bool Complete(MissingRecording entry) => Complete(entry.VoiceKey, entry.Position);

    internal bool Complete(string voiceKey, string position, Recording recording = null)
    {
        var key = (voiceKey, position);
        if (!entries.TryGetValue(key, out var entry)) return false;
        if (entry.Callout is { } role && (recording == null ||
            new RecordingSelection(recording, position) { Scene = entry.Scene }.Subject != role)) return false;
        entries.Remove(key);
        Revision++;
        return true;
    }

    internal static bool UsesExistingRecordingOnly(string position) =>
        position.StartsWith("addedtime/minutes", StringComparison.OrdinalIgnoreCase);

    internal static string Position(CommentaryCue cue)
    {
        var position = cue.AudioPosition ?? RecordingCatalog.DefaultPosition(cue.Scene);
        return UsesExistingRecordingOnly(position) ? RecordingCatalog.DefaultPosition(cue.Scene) : position;
    }

    internal bool Record(string voiceKey, CommentaryCue cue, bool hasFallback = false, Guid? matchId = null,
        CalloutRole? callout = null, MatchDiagnostics diagnostics = null, double now = 0)
    {
        if (string.IsNullOrEmpty(voiceKey))
            return false;
        var position = Position(cue);
        if (BaseVoiceLine.IsLegacyPosition(position))
            return false;
        if (!hasFallback || cue.RecordingScene.HasValue || cue.DedicatedMissing) callout ??= CalloutFor(cue);
        var scene = callout.HasValue ? cue.RecordingScene ?? cue.Scene : cue.Scene;
        var key = (voiceKey, position);
        if (entries.TryGetValue(key, out var existing))
        {
            if (callout.HasValue) diagnostics?.Register(now, cue, position, callout.Value, !existing.Callout.HasValue);
            entries[key] = existing with { Encounters = existing.Encounters + 1, HasFallback = hasFallback,
                Scene = !existing.Callout.HasValue && callout.HasValue ? scene : existing.Scene,
                Callout = existing.Callout ?? callout,
                MatchId = existing.MatchId == matchId ? matchId : null };
            return false;
        }
        entries.Add(key, new MissingRecording(voiceKey, scene, position, 1, hasFallback, matchId, callout));
        Revision++;
        if (callout.HasValue) diagnostics?.Register(now, cue, position, callout.Value, true);
        return true;
    }
}
