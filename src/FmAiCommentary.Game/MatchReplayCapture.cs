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
    private (Guid Match, long Generation)? selectionHistoryRecorded;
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
    private void RecordCueEvidence(CommentaryCue cue, double now, string action, string detail, RecordingSelection recording = null,
        CommentaryCue replacement = null)
    {
        playbackLog.EnqueueEvidence(cue.DiagnosticMatch ?? playbackTimeline.Match, now, "cue", new
        {
            cue = cue.DiagnosticId, scene = cue.Scene.ToString(), cue.Clock, cue.QueuedAt,
            cue.Source, signalIndex = cue.DiagnosticEventIndex ?? (cue.SignalIndex >= 0 ? cue.SignalIndex : null),
            originalCue = cue.TacticalTopic?.DiagnosticId ?? cue.ReplacedDiagnosticId,
            replacementCue = replacement?.DiagnosticId,
            replacementSignal = replacement?.SignalIndex,
            replacementHighlight = replacement == null ? (bool?)null : MatchCommentary.IsConfirmedHighlight(replacement),
            shotIndex = cue.ShotAttempt?.Index, shotClock = cue.ShotAttempt?.Clock,
            cue.Team, cue.Player, replay = cue.ReplayOf, action, detail,
            text = cue.LiveLine?.Text ?? recording?.Clip.Text ?? cue.DiagnosticText,
            line = cue.LiveLine?.Id ?? recording?.Clip.Name,
            position = recording?.Position ?? cue.AudioPosition,
            catalog = cue.Recordings != null && evidenceCatalogs.TryGetValue(cue.Recordings, out var catalogId) ? (int?)catalogId : null,
            audioSeconds = playingClip != null && recording != null ? (double?)playingClip.length : null,
            playerSample = action == "结束" && speaker != null && speaker.isPlaying ? (int?)speaker.timeSamples : null,
        });
    }

    [HideFromIl2Cpp]
    private void RecordPlaybackEnd(float now, string outcome)
    {
        if (playbackTimeline.Current is not { } cue)
            return;
        if (audioBeforeSound.HasValue)
            playbackLog.EnqueueEvidence(cue.DiagnosticMatch ?? playbackTimeline.Match, now, "audible", new
            {
                cue = cue.DiagnosticId, observed = false,
                reason = audibleSample.HasValue ? "播放器未观测到首段有声" : "未取得首段样本位置",
            });
        RecordCueEvidence(cue, now, "结束", outcome);
        Record(playbackTimeline.End(now, DateTimeOffset.UtcNow, outcome));
        audibleSample = null;
        audioBeforeSound = null;
    }

    [HideFromIl2Cpp]
    private void ObserveAudiblePlayback(float now)
    {
        if (audibleSample is not int first || playbackTimeline.Current is not { } cue || speaker == null || !speaker.isPlaying)
            return;
        if (speaker.timeSamples <= first)
        {
            audioBeforeSound = now;
            return;
        }
        playbackLog.EnqueueEvidence(cue.DiagnosticMatch ?? playbackTimeline.Match, now, "audible", new
        {
            cue = cue.DiagnosticId, observed = true, notBefore = audioBeforeSound, firstSample = first,
            observedSample = speaker.timeSamples, source = "player-position",
        });
        audibleSample = null;
        audioBeforeSound = null;
    }

    private static int? FirstAudibleSample(WavePcm pcm)
    {
        var index = Array.FindIndex(pcm.Samples, value => Math.Abs(value) >= WavePcm.AudibleSampleThreshold16Bit / 32768f);
        return index < 0 ? null : index / pcm.Channels;
    }

    [HideFromIl2Cpp]
    private void CaptureReplayInputs(MatchSnapshot snapshot, float now, bool keepTacticalTiming)
    {
        var match = playbackTimeline.Match;
        if (!evidenceMatchStarted)
        {
            evidenceMatchStarted = true;
            var selectionSeed = System.Random.Shared.Next();
            voiceLock.UseSelectionSeed(selectionSeed);
            playbackLog.EnqueueEvidence(match, now, "match-start", new { selectionSeed, fixture = voiceLock.MatchId });
        }
        var budget = tacticalBudget?.ReadState();
        playbackLog.EnqueueEvidence(match, now, "frame", new MatchReplayObservation(
            MatchReplayFrame.From(snapshot, keepTacticalTiming), reportedPlayback?.Mode.ToString(),
            reportedPlayback?.Speed, matchDate.Date, fixtureText, budget?.CanRequest == true, tacticalOpportunity,
            budget?.Used, budget?.Limit));
        if (configuration != null && !ReferenceEquals(configuration, evidenceConfiguration))
        {
            evidenceConfiguration = configuration;
            playbackLog.EnqueueEvidence(match, now, "rules", new
            {
                plugin = Plugin.CurrentVersion, configuration.RoutineCommentaryIntervalSeconds,
                configuration.StateOfPlayIntervalSeconds, configuration.TacticalAnalysisIntervalSeconds,
                configuration.HighlightFollowUpWindowSeconds, configuration.SentencePlaysPerMatch,
                configuration.TacticalAnalysisMaxCharacters, repetition.CrossMatchWindow,
            });
        }
    }

    [HideFromIl2Cpp]
    private void CaptureSelectionHistory(double now)
    {
        var key = (playbackTimeline.Match, repetitionGeneration);
        if (selectionHistoryRecorded == key)
            return;
        selectionHistoryRecorded = key;
        playbackLog.EnqueueEvidence(key.Match, now, "selection-history", new
        {
            history = repetition.Export(), repetition.CrossMatchWindow,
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
