using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class PlayerCallouts
{
    private readonly BaseVoiceCache cache;
    private readonly Func<ModelChoice, BaseVoiceLine, CancellationToken, Guid, Task<byte[]>> synthesize;
    private readonly Action<string> report;

    internal PlayerCallouts(BaseVoiceCache cache,
        Func<ModelChoice, BaseVoiceLine, CancellationToken, Guid, Task<byte[]>> synthesize, Action<string> report)
    {
        this.cache = cache;
        this.synthesize = synthesize;
        this.report = report;
    }

    // Only the game thread owns these tables. Background work returns a clip to its original task.
    private readonly HashSet<(int Id, string Side)> confirmed = new();
    private readonly HashSet<int> substitutedOff = new();
    private readonly Dictionary<(int Id, string Side, string Name, bool Real), (CancellationTokenSource Stop, Task<Recording> Clip)> clips = new();
    private Guid owner;
    private string signature;
    private volatile bool paused;

    internal Task Completion => Task.WhenAll(clips.Values.Select(job => job.Clip));
    internal Recording Ready(MatchPlayer player, Guid match, ModelChoice voice) =>
        !paused && owner == match && voice != null && signature == voice.VoiceSignature ? Ready(player) : null;

    internal Recording Ready(MatchPlayer player) =>
        clips.TryGetValue((player.Id, player.Side, player.Name, player.KnownRealPlayer), out var job) &&
        job.Clip.IsCompletedSuccessfully ? job.Clip.Result : null;

    private void Cancel((int Id, string Side, string Name, bool Real) key)
    {
        if (!clips.Remove(key, out var job)) return;
        job.Stop.Cancel();
        job.Stop.Dispose();
    }

    internal void Pause()
    {
        if (paused) return;
        // Cancelling an active request can release the next queued one before its own token is cancelled.
        paused = true;
        foreach (var key in clips.Keys.ToArray())
            if (!clips[key].Clip.IsCompletedSuccessfully || clips[key].Clip.Result == null) Cancel(key);
    }

    internal void Reset()
    {
        paused = true;
        foreach (var key in clips.Keys.ToArray()) Cancel(key);
        confirmed.Clear();
        substitutedOff.Clear();
        signature = null;
    }

    internal void Observe(MatchSnapshot frame, MatchPlayer[] roster, ModelChoice voice, Guid? match, Guid career,
        MatchDiagnostics diagnostics = null, double now = 0)
    {
        if (frame.AtFullTime) { Reset(); return; }
        if (frame.Mode == MatchMode.Replay || match == null) return;
        if (owner != match) { Reset(); owner = match.Value; }
        if (frame.BeforeOpening || frame.Signals.Any(s => MatchSignal.IsOpeningKickoff(s.Code, s.Clock)))
        {
            if (!MatchPlayer.ConfirmedLineup(roster)) { Reset(); return; }
            confirmed.Clear();
            substitutedOff.Clear();
            foreach (var player in roster)
                if (player.Starter) confirmed.Add((player.Id, player.Side));
            foreach (var key in clips.Keys.ToArray())
                if (!confirmed.Contains((key.Id, key.Side))) Cancel(key);
        }
        for (var i = 0; i < frame.Signals.Count; i++)
        {
            var signal = frame.Signals[i];
            if (signal.Clock > frame.Clock || !MatchSignal.IsConfirmedSubstitution(signal.Code)) continue;
            var incoming = ConfirmSubstitution(signal, roster) ?? signal.IncomingPlayers;
            if (incoming.Length == 0) continue;
            frame.ConfirmIncoming(i, incoming);
            foreach (var player in incoming)
                if (player.Side == signal.Team) confirmed.Add((player.Id, player.Side));
        }
        if (voice == null || confirmed.Count == 0) return;
        paused = false;
        var current = voice.VoiceSignature;
        if (signature != current)
        {
            foreach (var key in clips.Keys.ToArray()) Cancel(key);
            signature = current;
        }
        foreach (var player in roster)
        {
            if (player.Id <= 0 || player.Name == null || !confirmed.Contains((player.Id, player.Side))) continue;
            var key = (player.Id, player.Side, player.Name, player.KnownRealPlayer);
            if (clips.ContainsKey(key)) continue;
            var stop = new CancellationTokenSource();
            var token = stop.Token;
            diagnostics?.Add(now, "name-queued", new { player.Id, player.Side, player.Name, player.NameSource, frame.Clock });
            clips.Add(key, (stop, Task.Run(() => Prepare(voice, player, match.Value, career, token, diagnostics, now))));
        }
    }

    private MatchPlayer[] ConfirmSubstitution(MatchSignal signal, MatchPlayer[] roster)
    {
        if (signal.SubstitutionIds == null || signal.Team is not ("Home" or "Away")) return null;
        var count = signal.Code switch
        {
            "EventDoubleSubstitution" or "EventDoubleSubstitutionAtHalfTime" => 2,
            "EventTripleSubstitution" or "EventTripleSubstitutionAtHalfTime" => 3,
            _ => 1,
        };
        var ids = signal.SubstitutionIds.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length != count * 2 || ids.Any(substitutedOff.Contains)) return null;
        foreach (var id in ids)
        {
            var matches = roster.Where(player => player.Id == id).ToArray();
            if (matches.Length != 1 || matches[0].Side != signal.Team) return null;
        }
        var outgoing = ids.Where(id => confirmed.Contains((id, signal.Team))).ToArray();
        if (outgoing.Length != count) return null;
        substitutedOff.UnionWith(outgoing);
        return roster.Where(player => ids.Contains(player.Id) && !outgoing.Contains(player.Id)).ToArray();
    }

    private async Task<Recording> Prepare(ModelChoice voice, MatchPlayer player, Guid match, Guid career, CancellationToken token,
        MatchDiagnostics diagnostics, double now)
    {
        using var job = diagnostics?.Begin(now, player: player.Id);
        var generated = false;
        void Record(string result, Recording clip = null, string reason = null) =>
            diagnostics?.Add(job.Now, "name-audio", new
            {
                player.Id, player.Name, player.Side, voice.Model, voice.Voice, usageMatch = match,
                result, reason, seconds = job.Now - now, request = job.LastRequest, audio = diagnostics.RecordingInfo(job.Now, clip),
            });
        try
        {
            var clip = await cache.PrepareCallout(voice.VoiceSignature, player, career,
                (line, cancel) =>
                {
                    if (paused) throw new OperationCanceledException(cancel);
                    generated = true;
                    return synthesize(voice, line, cancel, match);
                }, token).ConfigureAwait(false);
            Record(generated ? "新录" : "复用", clip);
            report?.Invoke($"球员点名：场次 {match:N}，{player.Id}，{clip.Name}");
            return clip;
        }
        catch (OperationCanceledException) when (paused || token.IsCancellationRequested) { Record("取消"); }
        catch (Exception error)
        {
            Record("失败", reason: (error as VoiceServiceException)?.Failure.ToString() ?? error.GetType().Name);
            report?.Invoke($"球员点名未就绪：场次 {match:N}，{player.Id}，{(error as VoiceServiceException)?.Failure.ToString() ?? error.GetType().Name}");
        }
        return null;
    }
}
