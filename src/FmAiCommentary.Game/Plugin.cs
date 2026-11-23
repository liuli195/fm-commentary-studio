using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using FM.Match;
using FM.Match.Cutscene;
using FM.UI;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FmAiCommentary;

[BepInPlugin("fm-ai-commentary.core", "FM AI解说员", "0.1.0")]
public sealed class Plugin : BasePlugin
{
    public override void Load()
    {
        var probe = AddComponent<MatchPlaybackProbe>();
        probe.Startup(Path.Combine(Paths.PluginPath, "FM-AI-Commentary"), message => Log.LogWarning(message));
    }
}

public sealed class MatchPlaybackProbe : MonoBehaviour
{
    private const float FadeDuration = 0.4f;
    private MatchCommentary commentary;
    private readonly RecordingCatalog recordings = new(new System.Random());
    private MatchVoiceLock voiceLock;
    private BaseVoiceCache baseVoiceCache;
    private IReadOnlyList<BaseVoiceLine> baseVoiceLines;
    private string requestedVoiceSignature;
    private ModelChoice requestedVoiceChoice;
    private bool voiceGenerationEnabled;
    private HttpClient speechHttp;
    private DoubaoSpeechClient speech;
    private BaseVoiceRun readingVoice;
    private Task<(string Key, RecordingCatalog Catalog)?> readingPreviousVoice;
    private RecordingCatalog requestedVoiceLibrary;
    private string voiceMessage;
    private readonly HashSet<string> reportedSignals = new(StringComparer.Ordinal);
    private PlaybackLog playbackLog;
    private string configPath;
    private PluginConfiguration configuration;
    private string configMessage;
    private bool panelOpen;
    private bool panelInputFailed;
    private ModelChoices? openDropdown;
    private Vector2 choiceScroll;
    private AudioSource speaker;
    private AudioClip playingClip;
    private FMMatchUIComponent matchView;
    private bool competitionReadFailed;
    private bool lineupVisible;
    private float nextLineupScan;
    private float nextTrophyScan;
    private MatchCutscenePlaybackComponent trophyCutscene;
    private (int Home, int Away)? aggregateScore;
    private (MatchPlaybackMode Mode, float Speed)? reportedPlayback;
    private int lastLiveClock;
    private float nextAggregateScan;
    private float nextPoll;
    private float fadeStarted = -1f;

    public MatchPlaybackProbe(IntPtr pointer) : base(pointer) { }

    [HideFromIl2Cpp]
    internal void Startup(string directory, Action<string> reportLogFailure)
    {
        playbackLog = new PlaybackLog(Path.Combine(directory, "probe.log"), reportLogFailure);
        playbackLog.Write("插件已加载", overwrite: true);
        baseVoiceCache = new BaseVoiceCache(Path.Combine(directory, "voice-cache"));
        baseVoiceLines = BaseVoiceCache.LoadPackagedLines();
        speechHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(25),
            MaxResponseContentBufferSize = 4 * 1024 * 1024,
        };
        speech = new DoubaoSpeechClient(speechHttp);
        voiceLock = new MatchVoiceLock(recordings, baseVoiceCache.RememberLastVoice);
        readingPreviousVoice = Task.Run(() => baseVoiceCache.ReadLastVoice(baseVoiceLines));
        commentary = new MatchCommentary((cue, reason) => Record($"未播放：{cue.Scene}，{cue.Source}，{cue.Clock}，{reason}"));
        configPath = Path.Combine(directory, "config.json");
        LoadConfiguration();
        var audioRoot = Path.Combine(directory, "audio");
        foreach (var scene in Enum.GetValues<CommentaryScene>())
        {
            var basePosition = RecordingCatalog.DefaultPosition(scene);
            LoadPosition(scene, audioRoot, basePosition);
            if (MatchCommentary.IsPenaltySetup(scene))
                LoadPosition(scene, audioRoot, basePosition + "/late");
            var sampleStem = "sample-" + basePosition;
            var single = Path.Combine(directory, sampleStem + ".wav");
            if (File.Exists(single))
                LoadRecording(scene, single, Path.GetFileName(single));
            foreach (var variant in Directory.EnumerateFiles(directory, sampleStem + "-*.wav"))
                LoadRecording(scene, variant, Path.GetFileName(variant));
        }
        LoadPosition(CommentaryScene.DangerousAttack, audioRoot, "dangerousattack/alert");
        foreach (var position in MatchIntroduction.WeatherPositions)
        {
            recordings.RegisterPosition(position);
            LoadPosition(CommentaryScene.DynamicIntroductionFlavour, audioRoot, position);
        }
        LoadPosition(CommentaryScene.AttackingPressure, audioRoot, "pressure/against");
        LoadPosition(CommentaryScene.YellowCard, audioRoot, "yellowcard/early");
        LoadPosition(CommentaryScene.RedCard, audioRoot, "redcard/early");
        foreach (var side in new[] { "home", "away" })
            foreach (var result in new[] { "win", "draw", "loss" })
            {
                var position = $"recentform/{side}/{result}";
                recordings.RegisterPosition(position);
                LoadPosition(CommentaryScene.RecentForm, audioRoot, position);
            }
        LoadPosition(CommentaryScene.GoAheadGoal, audioRoot, "goaheadgoal/late");
        LoadPosition(CommentaryScene.ShootoutFirstKick, audioRoot, "shootoutfirstkick/run-up");
        LoadPosition(CommentaryScene.ShootoutKick, audioRoot, "shootoutkick/run-up");
        LoadPosition(CommentaryScene.ShootoutMustScoreKick, audioRoot, "shootoutmustscorekick/final");
        LoadPosition(CommentaryScene.ShootoutDecidingKick, audioRoot, "shootoutdecidingkick/final");
        LoadPosition(CommentaryScene.Penalty, audioRoot, "penalty/final-late");
        LoadPosition(CommentaryScene.PenaltyAppeal, audioRoot, "penaltyappeal/late");
        foreach (var line in baseVoiceLines)
            if (line.Position?.StartsWith("goalreplay/", StringComparison.Ordinal) == true ||
                line.Position?.StartsWith("penaltygoalreplay/", StringComparison.Ordinal) == true ||
                line.Position?.StartsWith("latesave/", StringComparison.Ordinal) == true ||
                line.Position?.StartsWith("penaltysave/", StringComparison.Ordinal) == true ||
                line.Position?.StartsWith("secondhalfrestart/", StringComparison.Ordinal) == true ||
                line.Position?.StartsWith("team-intros/finals/", StringComparison.Ordinal) == true ||
                line.Position?.StartsWith("trophycelebration/beat-2/", StringComparison.Ordinal) == true ||
                line.Position == "restart/pulls-one-back")
                LoadPosition(line.Scene, audioRoot, line.Position);
        for (var beat = 0; beat <= 4; beat++)
            LoadPosition(CommentaryScene.TrophyLift, audioRoot, $"trophycelebration/beat-{beat}");
        foreach (var scene in new[] { CommentaryScene.AggregateIntroduction, CommentaryScene.AggregateHalfTime,
            CommentaryScene.AggregateRestart, CommentaryScene.AggregateFullTime, CommentaryScene.AggregateGoalContext })
            foreach (var state in AggregateCommentary.StatePositions)
                LoadPosition(scene, audioRoot, $"{RecordingCatalog.DefaultPosition(scene)}/{state}");
        foreach (var side in new[] { "home", "away" })
        {
            LoadPosition(CommentaryScene.AggregateRestart, audioRoot, $"aggregaterestart/{side}-pulls-one-back");
            LoadPosition(CommentaryScene.AggregateRestart, audioRoot, $"aggregaterestart/{side}-extends-advantage");
            LoadPosition(CommentaryScene.AggregateGoalContext, audioRoot, $"aggregategoalcontext/{side}-pulls-one-back");
        }
        LoadPosition(CommentaryScene.Woodwork, audioRoot, "woodwork/bar");
        LoadPosition(CommentaryScene.Woodwork, audioRoot, "woodwork/post");
        LoadPosition(CommentaryScene.ShotGoalSequence, audioRoot, "lateshotgoalsequence");
        LoadPosition(CommentaryScene.ShotMissSequence, audioRoot, "shotmisssequence/close");
        LoadPosition(CommentaryScene.ShotMissSequence, audioRoot, "shotmisssequence/normal");
        LoadPosition(CommentaryScene.BigMiss, audioRoot, "bigmiss/reaction");
        LoadPosition(CommentaryScene.LateBigMiss, audioRoot, "latebigmiss/reaction");
        LoadPosition(CommentaryScene.VarReview, audioRoot, "varreview/offside-doubt");
        LoadPosition(CommentaryScene.VarReview, audioRoot, "varreview/consulting");
        LoadPosition(CommentaryScene.VarReview, audioRoot, "varreview/penalty-not-awarded");
        LoadPosition(CommentaryScene.VarReview, audioRoot, "goallinetechnology/not-goal");
        LoadPosition(CommentaryScene.VarReview, audioRoot, "goallinetechnology/sequence/wait");
        LoadPosition(CommentaryScene.VarGoalOverturnedOffside, audioRoot, "goallinetechnology/sequence/no-goal");
        LoadPosition(CommentaryScene.VarPenaltyReview, audioRoot, "varreview/penalty-doubt");
        LoadPosition(CommentaryScene.VarPenaltyReview, audioRoot, "varreview/penalty-doubt/late");
        LoadPosition(CommentaryScene.VarPenaltyConfirmed, audioRoot, "varpenaltyconfirmed/immediate");
        LoadPosition(CommentaryScene.VarPenaltyConfirmed, audioRoot, "varpenaltyconfirmed/late-immediate");
        for (var minutes = 1; minutes <= 6; minutes++)
            LoadPosition(CommentaryScene.AddedTimeLevel, audioRoot, $"addedtime/minutes{minutes}");
    }

    [HideFromIl2Cpp]
    private void LoadPosition(CommentaryScene scene, string audioRoot, string position)
    {
        var folder = Path.Combine(audioRoot, position);
        if (!Directory.Exists(folder))
            return;
        recordings.RegisterPosition(position);
        foreach (var file in Directory.EnumerateFiles(folder, "*.wav"))
            LoadRecording(scene, file, Path.GetRelativePath(audioRoot, file), position);
    }

    [HideFromIl2Cpp]
    private void LoadRecording(CommentaryScene scene, string filename, string name, string position = null)
    {
        try
        {
            using var recording = File.OpenRead(filename);
            recordings.Add(scene, name, WavePcm.Read(recording), position);
            Record($"录音已解码：{name}");
        }
        catch (Exception error)
        {
            Record($"录音加载失败：{name}，{error.Message}");
        }
    }

    private void Update()
    {
        if (playbackLog == null)
            return;

        try
        {
            var now = Time.unscaledTime;
            if (!panelInputFailed)
            {
                try
                {
                    ReadPanelKey();
                }
                catch (Exception)
                {
                    panelInputFailed = true;
                    Record("当前游戏无法读取 F8，播报继续运行。");
                }
            }
            PublishReadVoice();
            UpdateFade(now);
            if ((configuration?.Enabled ?? true) && now >= nextPoll)
                Poll(now);
        }
        catch (Exception error)
        {
            enabled = false;
            Record("验证已停止：" + error.Message);
        }
    }

    private void LoadConfiguration(bool refreshVoice = false)
    {
        try
        {
            configuration = PluginConfiguration.Load(configPath);
            configMessage = File.Exists(configPath) ? "" : "未找到 config.json，使用默认设置。";
            ReadSelectedVoice(refreshVoice);
        }
        catch (Exception)
        {
            configMessage = "配置文件无法读取，请检查文件格式。";
            Record(configMessage);
        }
    }

    [HideFromIl2Cpp]
    private void ReadSelectedVoice(bool refresh = false)
    {
        var choice = configuration?.SelectedVoice;
        var signature = choice?.VoiceSignature;
        var generate = configuration?.Enabled == true && choice?.Provider == DoubaoSpeechClient.Provider &&
            choice.ApiKey.Length > 0;
        if (signature == requestedVoiceSignature && choice?.ApiKey == requestedVoiceChoice?.ApiKey &&
            generate == voiceGenerationEnabled &&
            (readingVoice != null || !refresh && voiceMessage != null))
            return;
        requestedVoiceSignature = signature;
        requestedVoiceChoice = choice;
        voiceGenerationEnabled = generate;
        readingVoice?.Dispose();
        if (signature == null)
        {
            readingVoice = null;
            voiceMessage = null;
            return;
        }
        voiceMessage = generate ? "正在后台准备打底语音。" : "正在读取本机打底语音。";
        Record(voiceMessage);
        requestedVoiceLibrary = new RecordingCatalog(System.Random.Shared, shareStarterRecordings: true);
        readingVoice = new BaseVoiceRun(baseVoiceCache, signature, baseVoiceLines,
            generate ? (line, cancellation) => speech.SynthesizeAsync(choice, line.Text, cancellation, line.Direction, line.Delivery) : null);
    }

    [HideFromIl2Cpp]
    private void PublishReadVoice()
    {
        if (readingPreviousVoice?.IsCompleted == true)
        {
            var completedPrevious = readingPreviousVoice;
            readingPreviousVoice = null;
            if (completedPrevious.IsCompletedSuccessfully && completedPrevious.Result is { } previous)
                voiceLock.RestoreFallback(previous.Key, previous.Catalog, complete: previous.Catalog.Count == baseVoiceLines.Count);
            else
                _ = completedPrevious.Exception;
        }
        if (readingVoice == null)
            return;
        var finished = readingVoice.Completion.IsCompleted;
        if (readingVoice.DrainInto(requestedVoiceLibrary) is { } progress)
        {
            voiceLock.Offer(requestedVoiceSignature, requestedVoiceLibrary, complete: progress.Ready == progress.Total);
            voiceMessage = progress.Failure switch
            {
                VoiceServiceFailure.InvalidCredentials => "配音密钥无效，请检查配置。",
                VoiceServiceFailure.NoBalance => "配音额度不足，已保留准备好的语音。",
                VoiceServiceFailure.TryAgain => "暂时连不上配音服务，已保留准备好的语音。",
                VoiceServiceFailure.InvalidRequest => "请检查豆包语音合成 3.0 是否已开通，以及音色是否属于当前项目。",
                VoiceServiceFailure.InvalidAudio => "配音服务返回了无法播放的声音。",
                VoiceServiceFailure.Storage => "无法保存打底语音。",
                _ when progress.Ready < progress.Total && voiceGenerationEnabled => $"正在准备打底语音 {progress.Ready}/{progress.Total} 条。",
                _ when progress.Ready < progress.Total => $"已就绪 {progress.Ready}/{progress.Total} 条，请检查配音配置。",
                _ => $"打底语音已就绪 {progress.Ready}/{progress.Total} 条。",
            };
            if (progress.Failure.HasValue || progress.Ready == progress.Total || !voiceGenerationEnabled)
                Record($"{voiceMessage} 本次新生成 {progress.Generated} 条，复用 {progress.Ready - progress.Generated} 条。");
        }
        if (!finished)
            return;
        var completed = readingVoice;
        readingVoice = null;
        if (completed.Completion.IsFaulted)
        {
            voiceMessage = "无法读取打底语音。";
            Record(voiceMessage);
        }
        completed.Dispose();
    }

    private void ReadPanelKey()
    {
        var keyboard = Keyboard.current;
        if (keyboard == null)
            return;
        if (keyboard.f8Key.wasPressedThisFrame)
        {
            panelOpen = !panelOpen;
            openDropdown = null;
            if (panelOpen)
                LoadConfiguration(refreshVoice: true);
        }
        else if (panelOpen && keyboard.escapeKey.wasPressedThisFrame)
        {
            panelOpen = false;
            openDropdown = null;
        }
    }

    private void OnGUI()
    {
        if (!panelOpen)
            return;

        GUI.Box(new Rect(24, 72, 370, openDropdown.HasValue ? 360 : 155), "FM AI解说员");
        GUI.Label(new Rect(36, 100, 348, 24), voiceMessage ?? $"已加载 {recordings.Count} 条本机测试录音");
        GUI.Label(new Rect(36, 124, 348, 24), configMessage);
        if (configuration == null)
            return;

        DrawSelection(ModelChoices.Text, "写词", configuration.TextModels, configuration.ActiveTextModel, 152);
        DrawSelection(ModelChoices.Voice, "配音", configuration.VoiceProfiles, configuration.ActiveVoiceProfile, 186);
    }

    [HideFromIl2Cpp]
    private void DrawSelection(ModelChoices kind, string label, IReadOnlyList<ModelChoice> choices, string selected, int y)
    {
        var buttonText = label + " · 未选择";
        foreach (var choice in choices)
            if (choice.Id == selected)
                buttonText = label + " · " + choice.Name;

        if (GUI.Button(new Rect(36, y, 346, 28), buttonText))
        {
            openDropdown = openDropdown == kind ? null : kind;
            choiceScroll = Vector2.zero;
        }
        if (openDropdown != kind)
            return;

        if (choices.Count == 0)
        {
            GUI.Label(new Rect(42, 225, 334, 24), "请先在配置文件中添加模型。");
            return;
        }

        choiceScroll = GUI.BeginScrollView(new Rect(36, 224, 346, 194), choiceScroll,
            new Rect(0, 0, 325, choices.Count * 30));
        try
        {
            for (var i = 0; i < choices.Count; i++)
            {
                if (!GUI.Button(new Rect(0, i * 30, 325, 27), choices[i].Name))
                    continue;
                try
                {
                    configuration = PluginConfiguration.Select(configPath, kind, choices[i].Id);
                    if (kind == ModelChoices.Voice)
                        ReadSelectedVoice();
                    configMessage = "已保存当前选择。";
                }
                catch (Exception)
                {
                    configMessage = "选择未保存，请检查配置文件。";
                }
                openDropdown = null;
                break;
            }
        }
        finally
        {
            GUI.EndScrollView();
        }
    }

    private void Poll(float now)
    {
        nextPoll = now + 0.25f;
        if (matchView == null || !matchView.gameObject.activeInHierarchy)
        {
            if (speaker != null && speaker.isPlaying && fadeStarted < 0f)
                Fade(now);
            matchView = null;
            foreach (var candidate in Resources.FindObjectsOfTypeAll<FMMatchUIComponent>())
            {
                if (candidate != null && candidate.gameObject.activeInHierarchy)
                {
                    matchView = candidate;
                    break;
                }
            }
            lineupVisible = false;
            nextLineupScan = 0;
            if (matchView == null)
            {
                ClearFormAtMainMenu();
                nextPoll = now + 1f;
                return;
            }
        }

        var matchId = ReadFixtureId();
        var frame = matchView.m_currentMatchFrame;
        if (frame == null)
        {
            if (ReadLineup(now))
            {
                if (voiceLock.ObserveMatch(matchId, startsAgain: commentary.IsNewLiveOpening(0, 0, 0, MatchMode.Idle)))
                {
                    ClearMatchPresentationData();
                    commentary.Reset();
                    lastLiveClock = 0;
                }
                var competition = ReadCompetition();
                ObservePlayback(new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), competition, true,
                    aggregate: ReadAggregateScore(now, competition), weather: ReadWeather()), now);
            }
            else if (speaker != null && speaker.isPlaying && fadeStarted < 0f)
                Fade(now);
            return;
        }

        var gameMode = frame.CurrentPlaybackMode;
        var mode = gameMode switch
        {
            MatchPlaybackMode.Highlight or MatchPlaybackMode.CommentaryHighlight => MatchMode.Highlights,
            MatchPlaybackMode.Replay or MatchPlaybackMode.ReplaySlowMo or MatchPlaybackMode.ReplayStopped
                or MatchPlaybackMode.ReplaySuperSlowMo => MatchMode.Replay,
            _ => MatchMode.Idle,
        };
        var openingAfterOldMatch = commentary.IsNewLiveOpening(frame.CurrentTimeSlice, frame.HomeGoals, frame.AwayGoals, mode);
        if (voiceLock.ObserveMatch(matchId, openingAfterOldMatch))
        {
            ClearMatchPresentationData();
            commentary.Reset();
        }
        else if (openingAfterOldMatch)
            ClearMatchPresentationData();
        if (mode != MatchMode.Replay)
            lastLiveClock = frame.CurrentTimeSlice;
        var gameSpeed = MathF.Round(frame.CurrentPlaybackSpeed, 2);
        if (reportedPlayback is not { } previousPlayback || previousPlayback.Mode != gameMode ||
            !Mathf.Approximately(previousPlayback.Speed, gameSpeed))
        {
            reportedPlayback = (gameMode, gameSpeed);
            Record(FormattableString.Invariant($"比赛播放状态：{gameMode}，速度 {gameSpeed:0.##}，{frame.CurrentTimeSlice}"));
        }
        var signals = ReadSignals(frame, terminalOnly: mode != MatchMode.Highlights);
        foreach (var signal in signals)
            if (reportedSignals.Add(signal.Code))
                Record($"已读到比赛事件：{signal.Code}，{signal.Clock}");

        var matchCompetition = ReadCompetition();
        var atLineup = frame.CurrentTimeSlice == 0 && mode != MatchMode.Replay && ReadLineup(now);
        var needLeagueFixture = frame.CurrentTimeSlice <= 60 || signals.Any(signal => MatchSignal.IsFinalResult(signal.Code));
        var snapshot = new MatchSnapshot(frame.CurrentTimeSlice, frame.HomeGoals, frame.AwayGoals, mode, signals, matchCompetition,
            atLineup,
            frame.CurrentTimeSlice >= 22000 && ReadTrophyCutscene(now),
            mode == MatchMode.Replay ? aggregateScore : ReadAggregateScore(now, matchCompetition),
            atLineup ? ReadWeather() : "",
            needLeagueFixture ? ReadLeagueFixture() : null);
        ObservePlayback(snapshot, now);
    }

    [HideFromIl2Cpp]
    private void ClearMatchPresentationData()
    {
        aggregateScore = null;
        nextAggregateScan = 0;
        trophyCutscene = null;
        nextTrophyScan = 0;
        reportedPlayback = null;
        reportedSignals.Clear();
    }

    [HideFromIl2Cpp]
    private void ObservePlayback(MatchSnapshot snapshot, float now)
    {
        RecordingCatalog activeRecordings = null;
        var decision = commentary.Observe(snapshot, now, speaker != null && speaker.isPlaying,
            cue => (activeRecordings ??= voiceLock.ForMatch(requestedVoiceSignature)).HasRecording(cue));
        if (decision.StopCurrent && speaker != null && speaker.isPlaying)
        {
            speaker.Stop();
            fadeStarted = -1f;
            Record("按比赛信号停止当前播报。");
        }
        if (decision.FadeCurrent && fadeStarted < 0f)
            Fade(now);
        if (decision.Next != null && !Play(decision.Next, activeRecordings ?? voiceLock.ForMatch(requestedVoiceSignature), now))
            commentary.MarkPlaybackFailed(speaker != null && speaker.isPlaying);
    }

    [HideFromIl2Cpp]
    private bool ReadLineup(float now)
    {
        if (now < nextLineupScan)
            return lineupVisible;
        nextLineupScan = now + 1f;
        lineupVisible = false;
        try
        {
            foreach (var document in Resources.FindObjectsOfTypeAll<UIDocument>())
            {
                if (document != null && document.gameObject.activeInHierarchy && HasLineup(document.rootVisualElement))
                {
                    lineupVisible = true;
                    break;
                }
            }
        }
        catch (Exception)
        {
            // The clock-based opening remains available if the game UI cannot be read.
            nextLineupScan = now + 5f;
        }
        return lineupVisible;
    }

    [HideFromIl2Cpp]
    private static bool HasLineup(VisualElement element)
    {
        if (element == null)
            return false;
        if (MatchIntroduction.IsLineupMarker(element.name) || MatchIntroduction.IsLineupMarker(element.GetType().Name))
            return true;
        for (var index = 0; index < element.childCount; index++)
            if (HasLineup(element.ElementAt(index)))
                return true;
        return false;
    }

    [HideFromIl2Cpp]
    private (int Home, int Away)? ReadAggregateScore(float now, string competition)
    {
        if (now < nextAggregateScan || (lastLiveClock > 60 && !aggregateScore.HasValue &&
            !competition.Contains("Cup", StringComparison.OrdinalIgnoreCase) && !competition.Contains("Knockout", StringComparison.OrdinalIgnoreCase) &&
            !competition.Contains("Europa", StringComparison.OrdinalIgnoreCase) && !competition.Contains("Champions", StringComparison.OrdinalIgnoreCase)))
            return aggregateScore;
        nextAggregateScan = now + 1f;
        try
        {
            foreach (var document in Resources.FindObjectsOfTypeAll<UIDocument>())
            {
                if (document == null || !document.gameObject.activeInHierarchy)
                    continue;
                int? home = null;
                int? away = null;
                FindAggregateScores(document.rootVisualElement, false, ref home, ref away);
                if (home.HasValue && away.HasValue)
                {
                    aggregateScore = (home.Value, away.Value);
                    break;
                }
            }
        }
        catch (Exception)
        {
            nextAggregateScan = now + 5f;
        }
        return aggregateScore;
    }

    [HideFromIl2Cpp]
    private static void FindAggregateScores(VisualElement element, bool isSecondLeg, ref int? home, ref int? away)
    {
        if (element == null || (home.HasValue && away.HasValue))
            return;
        if (element.name == "SIVisible_IsSecondLeg")
        {
            if (!element.visible || element.resolvedStyle.display == DisplayStyle.None)
                return;
            isSecondLeg = true;
        }
        if (isSecondLeg && element is TextElement text && int.TryParse(text.text, out var score) && score is >= 0 and <= 99)
        {
            if (element.name == "AggHomeScore")
                home = score;
            else if (element.name == "AggAwayScore")
                away = score;
        }
        for (var index = 0; index < element.childCount; index++)
            FindAggregateScores(element.ElementAt(index), isSecondLeg, ref home, ref away);
    }

    [HideFromIl2Cpp]
    private bool ReadTrophyCutscene(float now)
    {
        try
        {
            if (IsTrophyCutscene(trophyCutscene))
                return true;
            if (now < nextTrophyScan)
                return false;
            nextTrophyScan = now + 0.5f;
            foreach (var candidate in Resources.FindObjectsOfTypeAll<MatchCutscenePlaybackComponent>())
            {
                if (!IsTrophyCutscene(candidate))
                    continue;
                trophyCutscene = candidate;
                return true;
            }
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    [HideFromIl2Cpp]
    private static bool IsTrophyCutscene(MatchCutscenePlaybackComponent cutscene) => cutscene != null &&
        cutscene.gameObject.activeInHierarchy && cutscene.IsCutscenePlaying && cutscene.m_auditCutsceneEvent == CutsceneEvents.TrophyCelebration;

    [HideFromIl2Cpp]
    private string ReadCompetition()
    {
        try
        {
            var info = matchView?.m_controller?.Setup?.MatchInfo;
            return info.HasValue
                ? $"{info.Value.competitionType} {info.Value.subCompetitionType} {info.Value.stageType} {info.Value.trophyType}"
                : "";
        }
        catch (Exception exception)
        {
            if (!competitionReadFailed)
            {
                Record($"暂未读到赛事信息：{exception.GetType().Name}");
                competitionReadFailed = true;
            }
            return "";
        }
    }

    [HideFromIl2Cpp]
    private string ReadWeather()
    {
        try
        {
            return matchView?.m_controller?.Setup?.MatchLightingAndWeatherSetup.precipitationType.ToString() ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }

    [HideFromIl2Cpp]
    private LeagueFixture? ReadLeagueFixture()
    {
        try
        {
            var setup = matchView?.m_controller?.Setup;
            if (setup == null)
                return null;
            var info = setup.MatchInfo;
            var ids = setup.UniqueIds;
            if (info.userTeamId is not (0 or 1) || ids.teamUniqueId <= 0 ||
                ids.parentCompUniqueId <= 0 || ids.matchUniqueId <= 0 || info.competitionYear == 0)
                return null;
            return new LeagueFixture(ids.teamUniqueId, ids.parentCompUniqueId, ids.subCompUniqueId,
                info.competitionYear, ids.matchUniqueId, info.userTeamId == (sbyte)FixtureTeam.Home);
        }
        catch (Exception)
        {
            return null;
        }
    }

    [HideFromIl2Cpp]
    private long ReadFixtureId()
    {
        try
        {
            return matchView?.m_controller?.Setup?.UniqueIds.matchUniqueId ?? 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    [HideFromIl2Cpp]
    private void ClearFormAtMainMenu()
    {
        try
        {
            if (MultiplayerManager.Exists() && MultiplayerManager.Instance.GameState == GameState.MainMenu)
            {
                commentary.Reset();
                commentary.ClearRecentForm();
                voiceLock.ObserveMatch(0, startsAgain: true);
                lastLiveClock = 0;
                ClearMatchPresentationData();
            }
        }
        catch (Exception)
        {
            // Loading screens can temporarily hide the game state.
        }
    }

    private void UpdateFade(float now)
    {
        if (fadeStarted < 0f)
            return;
        if (speaker == null || !speaker.isPlaying)
        {
            fadeStarted = -1f;
            return;
        }
        speaker.volume = Mathf.Clamp01(1f - ((now - fadeStarted) / FadeDuration));
        if (now - fadeStarted >= FadeDuration)
        {
            speaker.Stop();
            fadeStarted = -1f;
        }
    }

    private void Fade(float now)
    {
        fadeStarted = now;
        Record("离开当前播放时机，开始淡出。");
    }

    [HideFromIl2Cpp]
    private bool Play(CommentaryCue cue, RecordingCatalog activeRecordings, float now)
    {
        var selection = activeRecordings.Reserve(cue);
        if (selection == null)
            return false;
        var recording = selection.Clip;

        if (speaker == null)
        {
            speaker = gameObject.AddComponent<AudioSource>();
            if (speaker == null)
                throw new InvalidOperationException("游戏未能创建录音播放器。");
            speaker.playOnAwake = false;
            speaker.spatialBlend = 0f;
        }

        var name = recording.Name;
        var decoded = recording.Audio;
        var clip = AudioClip.Create(name, decoded.Samples.Length / decoded.Channels,
            decoded.Channels, decoded.SampleRate, stream: false);
        if (clip == null)
        {
            Record($"录音未能开播：{name}，无法创建录音");
            return false;
        }
        if (!clip.SetData(decoded.Samples, 0))
        {
            Destroy(clip);
            Record($"录音未能开播：{name}，无法写入录音数据");
            return false;
        }

        if (playingClip != null)
        {
            if (speaker.isPlaying)
                Record($"打断：{playingClip.name}，改播 {recording.Name}");
            speaker.Stop();
            speaker.clip = null;
            Destroy(playingClip);
        }

        playingClip = clip;
        speaker.clip = clip;
        speaker.volume = 1f;
        fadeStarted = -1f;
        Record($"录音已挂到播放器：{name}，{cue.Source}，{cue.Clock}");
        speaker.Play();
        if (speaker.isPlaying)
        {
            activeRecordings.MarkPlayed(selection);
            commentary.MarkPlaybackStarted(cue, now);
            Record($"已开播：{name}，{cue.Scene}，{cue.Source}，{cue.Clock}");
            return true;
        }
        Record($"录音未能开播：{name}");
        return false;
    }

    [HideFromIl2Cpp]
    private static MatchSignal[] ReadSignals(MatchFrame frame, bool terminalOnly)
    {
        var events = frame.CommentaryEvents;
        if (events == null)
            return Array.Empty<MatchSignal>();

        var firstIndex = Math.Max(0, frame.CurrentFirstEventIndex);
        var lastIndex = Math.Min(frame.CurrentLastEventIndex, events.Count - 1);
        if (lastIndex < firstIndex)
            return Array.Empty<MatchSignal>();
        var signals = new List<MatchSignal>(lastIndex - firstIndex + 1);
        for (var index = firstIndex; index <= lastIndex; index++)
        {
            var matchEvent = events[index];
            if (matchEvent == null)
                continue;
            var code = matchEvent.CommentaryEventID.ToString();
            if (terminalOnly && !MatchSignal.IsFinalResult(code) && !MatchSignal.IsShootoutEvent(code) &&
                !MatchSignal.IsGoalLineNoGoal(code) && !MatchSignal.IsHalftimeResult(code) && code != "EventHalfTimeExtraTime")
                continue;
            var display = MatchSignal.NeedsDisplayText(code) ? ReadDisplayText(matchEvent, MatchSignal.NeedsSaveDescription(code)) : "";
            var team = terminalOnly && !MatchSignal.IsShootoutEvent(code) ? "" : matchEvent.Team.ToString();
            var eventId = matchEvent.CommentaryEventID;
            signals.Add(new MatchSignal(index, matchEvent.TimeSlice, code, display, team,
                nativePenaltyContext: !terminalOnly && eventId.TakePenalty(),
                nativeSendingOff: !terminalOnly && eventId.IsSentOffEvent(),
                nativeFreeKickTaken: !terminalOnly && eventId.ShotFreeKick(),
                nativeCornerTaken: !terminalOnly && eventId.TakeCornerKick(),
                nativeAnyGoal: !terminalOnly && eventId.IsAnyTypeOfGoal()));
        }
        return signals.ToArray();
    }

    [HideFromIl2Cpp]
    private static string ReadDisplayText(MatchCommentaryEvent matchEvent, bool includePast)
    {
        try
        {
            var present = JoinDisplayParts(matchEvent.TextPresent);
            return includePast ? present + " " + JoinDisplayParts(matchEvent.TextPast) : present;
        }
        catch (Exception)
        {
            return "";
        }
    }

    [HideFromIl2Cpp]
    private static string JoinDisplayParts(Il2CppStringArray parts)
    {
        if (parts == null)
            return "";
        var text = new string[Math.Min(parts.Length, 8)];
        for (var index = 0; index < text.Length; index++)
            text[index] = parts[index];
        return string.Join(" ", text);
    }

    private void OnDestroy()
    {
        readingVoice?.Dispose();
        readingVoice = null;
        speechHttp?.Dispose();
        if (playingClip != null)
            Destroy(playingClip);
    }

    private void Record(string message) => playbackLog.Write(message);
}
