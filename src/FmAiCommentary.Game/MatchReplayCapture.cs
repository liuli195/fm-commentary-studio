using System;
using System.Collections.Generic;
using FM.Match;
using Il2CppInterop.Runtime.Attributes;

namespace FmAiCommentary;

public sealed partial class MatchPlaybackProbe
{
    private readonly Dictionary<RecordingCatalog, int> evidenceCatalogs = new();
    private PluginConfiguration evidenceConfiguration;
    private bool evidenceMatchStarted;
    private MatchDiagnostics diagnostics;
    private bool evidenceSawOpening;
    private bool evidenceAtFullTime;
    private MatchLogContinuity evidenceContinuity = new();
    private bool evidenceMatchSealed;
    private readonly Queue<(Guid Match, float Second, string IncompleteReason)> matchesToFinish = new();
    private (Guid Match, long Generation, int Window, double Share)? selectionHistoryRecorded;
    private int? audibleSample;
    private double? audioBeforeSound;
    private (int? Start, int? End, int? EndClock, string Mode, int? ReplayClock)? previousHighlightEvidence;

    [HideFromIl2Cpp]
    private void CaptureNativeHighlight(MatchFrame frame, float now)
    {
        var mode = frame.CurrentPlaybackMode.ToString();
        var current = ReadNativeHighlight(frame, mode);
        if (previousHighlightEvidence == current)
            return;
        previousHighlightEvidence = current;
        playbackLog.EnqueueEvidence(playbackTimeline.Match, now, "highlight", new
        {
            current.Start, current.End, current.EndClock, current.Mode, current.ReplayClock, clock = frame.CurrentTimeSlice,
            firstEvent = frame.CurrentFirstEventIndex, lastEvent = frame.CurrentLastEventIndex,
            source = "game-match-frame",
        });
    }

    [HideFromIl2Cpp]
    private static (int? Start, int? End, int? EndClock, string Mode, int? ReplayClock)
        ReadNativeHighlight(MatchFrame frame, string mode)
    {
        try
        {
            return (frame._ChosenHighlightStartIndex_k__BackingField, frame._ChosenHighlightEndIndex_k__BackingField,
                frame._ChosenHighlightEndTimeSlice_k__BackingField, mode,
                frame.ReplayStartedData?.MatchCommentaryEvent?.TimeSlice);
        }
        catch (Exception)
        {
            // Optional native metadata can disappear on a controller transition.
            return (null, null, null, mode, null);
        }
    }

    [HideFromIl2Cpp]
    private void NoteRecordingPlayback(CommentaryCue cue, double now, string action, string reason, RecordingSelection recording,
        bool startingPlayer = false)
    {
        var line = playbackTimeline.Note(cue, now, DateTimeOffset.UtcNow, action, $"录音 {recording.Clip.Name}，{reason}");
        playbackLog.EnqueueMatchText(cue.DiagnosticMatch ?? playbackTimeline.Match, line);
        RecordCueEvidence(cue, now, action, reason, recording);
        if (action == "开播失败")
            playbackLog.EnqueueEvidence(cue.DiagnosticMatch ?? playbackTimeline.Match, now, "device-failure", new
            {
                cue.Clock, cue.Source, scene = cue.Scene.ToString(), signal = cue.ReplaySignalIndex,
                line = ReplayRecordingIdentity.For(recording.Clip.Name), reason, startingPlayer,
            });
    }

    [HideFromIl2Cpp]
    private void RecordCueEvidence(CommentaryCue cue, double now, string action, string detail, RecordingSelection recording = null,
        CommentaryCue replacement = null, bool? counted = null, bool? naturalEnd = null)
    {
        var current = ReferenceEquals(playbackTimeline.Current, cue) ? playingFixed : null;
        playbackTimeline.RecordCueEvidence(playbackLog, cue, now, action, detail, recording, replacement,
            cue.Recordings != null && evidenceCatalogs.TryGetValue(cue.Recordings, out var catalogId) ? catalogId : null,
            current?.Seconds ?? recording?.Clip.Seconds,
            action == "结束" && speaker != null && speaker.isPlaying ? speaker.timeSamples : null, counted, naturalEnd, current?.Text);
    }

    [HideFromIl2Cpp]
    private void RecordPlaybackEnd(float now, string outcome, bool natural = false)
    {
        if (playbackTimeline.Current is not { } cue)
            return;
        if (audioBeforeSound.HasValue)
            playbackLog.EnqueueEvidence(cue.DiagnosticMatch ?? playbackTimeline.Match, now, "audible", new
            {
                cue = cue.DiagnosticId, observed = false,
                reason = audibleSample.HasValue ? "播放器未观测到首段有声" : "未取得首段样本位置",
            });
        RecordCueEvidence(cue, now, "结束", outcome, naturalEnd: natural || outcome == "播完");
        playbackLog.EnqueueMatchText(cue.DiagnosticMatch ?? playbackTimeline.Match,
            playbackTimeline.End(now, DateTimeOffset.UtcNow, outcome));
        playingFixed = null;
        onBodyHeard = null;
        audibleSample = null;
        audioBeforeSound = null;
    }

    [HideFromIl2Cpp]
    private void ObserveAudiblePlayback(float now)
    {
        if (liveSpeech is { Cue.IsPrematch: true, Started: true, Audible: false } intro &&
            speaker != null && speaker.isPlaying && intro.ObserveFirstSound(speaker.timeSamples))
            RegisterLivePlayback(intro, now);
        if (playbackTimeline.Current is not { } cue || speaker == null || !speaker.isPlaying)
            return;
        ObservePlaybackSamples(cue, now, speaker.timeSamples, UnityEngine.Time.realtimeSinceStartupAsDouble, "player-position");
    }

    [HideFromIl2Cpp]
    private void ObservePlaybackSamples(CommentaryCue cue, float now, int samples, double observedAt, string source)
    {
        if (playingFixed != null && playingFixed.Observe(samples, observedAt, calloutPolicy))
        {
            playbackLog.EnqueueEvidence(cue.DiagnosticMatch ?? playbackTimeline.Match, now, "body-audible", new
            {
                cue = cue.DiagnosticId, firstSample = playingFixed.BodySample, observedSample = samples, source,
            });
            if (cue.DiagnosticMatch == playbackTimeline.Match)
                onBodyHeard?.Invoke();
        }
        if (audibleSample is not int first)
            return;
        if (samples <= first)
        {
            audioBeforeSound = now;
            return;
        }
        playbackLog.EnqueueEvidence(cue.DiagnosticMatch ?? playbackTimeline.Match, now, "audible", new
        {
            cue = cue.DiagnosticId, observed = true, notBefore = audioBeforeSound, firstSample = first,
            observedSample = samples, source, nameAt = playingFixed?.NameAt,
        });
        audibleSample = null;
        audioBeforeSound = null;
    }

    [HideFromIl2Cpp]
    private void CaptureFixedAudio(CommentaryCue cue, double now, FixedPlayback playback)
    {
        playbackLog.EnqueueEvidence(cue.DiagnosticMatch ?? playbackTimeline.Match, now, "fixed-audio", new
        {
            cue = cue.DiagnosticId, cue.Clock, cue.Source, scene = cue.Scene.ToString(), signal = cue.ReplaySignalIndex,
            line = ReplayRecordingIdentity.For(playback.Body.Clip.Name), nameText = playback.Decision.Name?.Text,
            playback.Seconds, playback.NameSample, playback.BodySample, playback.Audio.SampleRate,
            script = diagnostics?.RecordingInfo(now, playback.Body.Clip),
        });
    }

    [HideFromIl2Cpp]
    private void CaptureReplayInputs(MatchSnapshot snapshot, float now, bool keepTacticalTiming, bool nativeFrame)
    {
        if (evidenceMatchSealed)
            return;
        var match = playbackTimeline.Match;
        if (!evidenceMatchStarted)
        {
            evidenceMatchStarted = true;
            evidenceSawOpening = snapshot.Mode != MatchMode.Replay && snapshot.Clock is >= 0 and <= 60 &&
                snapshot.HomeGoals == 0 && snapshot.AwayGoals == 0;
            var selectionSeed = System.Random.Shared.Next();
            voiceLock.UseSelectionSeed(selectionSeed);
            var usageMatch = usageLedger.MatchForFixture(voiceLock.MatchId);
            playbackLog.EnqueueEvidence(match, now, "match-start", new
            {
                selectionSeed, fixture = voiceLock.MatchId, openingObserved = evidenceSawOpening,
                usageMatch,
                plugin = Plugin.CurrentVersion, game = reportedGameVersion,
            });
            diagnostics = new MatchDiagnostics(playbackLog, match, voiceLock.MatchId, usageMatch);
            adaptiveWriter.Prompts.Attach(diagnostics, now);
        }
        else
            diagnostics?.ObserveUsageMatch(now, voiceLock.MatchId, usageLedger);
        evidenceAtFullTime |= snapshot.AtFullTime;
        var budget = tacticalBudget?.ReadState();
        var observation = new MatchReplayObservation(
            MatchReplayFrame.From(snapshot, keepTacticalTiming), reportedPlayback?.Mode.ToString(),
            reportedPlayback?.Speed, matchDate.Date, fixtureText, tacticalPreparation.Enabled && budget?.CanRequest == true, tacticalOpportunity,
            budget?.Used, budget?.Limit, nativeFrame);
        evidenceContinuity.Observe(observation, now);
        playbackLog.EnqueueEvidence(match, now, "frame", observation);
        CaptureReplayRules(now);
    }

    [HideFromIl2Cpp]
    private void CaptureReplayRules(float now)
    {
        if (evidenceMatchStarted && !evidenceMatchSealed && configuration != null && !ReferenceEquals(configuration, evidenceConfiguration))
        {
            evidenceConfiguration = configuration;
            playbackLog.EnqueueEvidence(playbackTimeline.Match, now, "rules", new MatchReplayRules(Plugin.CurrentVersion,
                configuration.RoutineCommentaryIntervalSeconds, configuration.StateOfPlayIntervalSeconds,
                configuration.TacticalAnalysisIntervalSeconds, configuration.HighlightFollowUpWindowSeconds,
                configuration.SentencePlaysPerMatch, configuration.TacticalAnalysisMaxCharacters, repetition.CrossMatchWindow,
                tacticalPreparation.Enabled));
        }
    }

    [HideFromIl2Cpp]
    private void FinishReplayEvidence(float now)
    {
        if (!evidenceMatchStarted || evidenceMatchSealed || playbackLog == null)
            return;
        evidenceContinuity.Finish();
        var reason = !evidenceSawOpening ? "未取得开场记录" :
            commentary?.HasFinished != true ? "未确认终场" :
            playbackTimeline.Current != null || commentary.HasPendingClosing ? "终场播报尚有未完成记录" :
            evidenceContinuity.IncompleteReason;
        matchesToFinish.Enqueue((playbackTimeline.Match, now, reason));
        evidenceMatchSealed = true;
    }

    [HideFromIl2Cpp]
    private void FlushMatchFinishes()
    {
        while (matchesToFinish.TryDequeue(out var finished))
            playbackLog.FinishMatch(finished.Match, finished.Second, complete: finished.IncompleteReason == null,
                finished.IncompleteReason ?? "完整比赛");
    }

    [HideFromIl2Cpp]
    private void CaptureSelectionHistory(double now)
    {
        var key = (playbackTimeline.Match, repetitionGeneration, repetition.CrossMatchWindow, repetition.MinimumShare);
        if (selectionHistoryRecorded == key)
            return;
        selectionHistoryRecorded = key;
        var history = repetition.Export();
        playbackLog.EnqueueEvidence(key.Match, now, "selection-history", new
        {
            history = ReplayRecordingIdentity.History(history),
            repetition.MinimumShare,
            available = repetitionVoice != null,
            current = Array.ConvertAll(repetition.CurrentReplayPlays(), ReplayRecordingIdentity.Play),
            repetition.CrossMatchWindow,
        });
    }

    [HideFromIl2Cpp]
    private RecordingCatalog ReplayCatalog(CommentaryCue cue, float now)
    {
        var catalog = voiceLock.ForCue(cue, requestedVoiceSignature);
        if (!evidenceCatalogs.TryGetValue(catalog, out var id))
        {
            id = evidenceCatalogs.Count + 1;
            evidenceCatalogs.Add(catalog, id);
            playbackLog.EnqueueEvidence(playbackTimeline.Match, now, "catalog", new
            {
                id, inventory = catalog.ReplayInventory(),
            });
        }
        return catalog;
    }
}
