using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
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
    private const int SettingsChoicesPerPage = 5;
    private const string AdaptiveCapacityMessage = "语音库空间不足，部分补录暂缓。腾出空间后重新载入配置即可重试。";
    private MatchCommentary commentary;
    private readonly RecordingCatalog recordings = new(new System.Random());
    private MatchVoiceLock voiceLock;
    private readonly MissingAudio missingAudio = new();
    private readonly PlaybackRepetition repetition = new();
    private string repetitionVoice;
    private string pendingHistoryVoice;
    private float nextHistoryRead;
    private long repetitionGeneration;
    private string presentationFixture;
    private RepetitionStore repetitionStore;
    private readonly RepeatBacklog repeatBacklog = new();
    private Task<RepetitionPlanItem[]> repeatPlanning;
    private CancellationTokenSource repeatPlanningStop;
    private (string Key, long Revision, long Inventory, int Window, double Target, int CrossWindow, double Share, int Gap) repeatPlanInput;
    private (string Key, long Revision, long Inventory, int Window, double Target, int CrossWindow, double Share, int Gap) lastRepeatPlan;
    private long adaptiveInventoryRevision;
    private RecordingCatalog sentenceAliasCatalog;
    private long sentenceAliasRevision;
    private readonly CancellationTokenSource adaptiveStop = new();
    private readonly ConcurrentQueue<string> modelLog = new();
    private readonly HashSet<string> adaptiveAudioRejected = new(StringComparer.OrdinalIgnoreCase);
    private TextModelClient adaptiveWriter;
    private VoiceTranscriptClient transcriptClient;
    private HttpClient transcriptHttp;
    private Task<(PreparedAdaptiveAudio Audio, BaseVoiceLine? Draft, Exception Failure)> adaptiveJob;
    private CancellationTokenSource adaptiveJobStop;
    private (bool Enabled, string Voice, string VoiceCredential, string Endpoint, string Model, string TextCredential,
        string TranscriptEndpoint, string CommentaryStyle) adaptiveRequestSettings;
    private (string Voice, string Position, string Retired, long Configuration) adaptiveDraftKey;
    private BaseVoiceLine? adaptiveDraft;
    private PreparedAdaptiveAudio adaptivePrepared;
    private MissingRecording adaptiveRequest;
    private bool adaptiveIsRepeat;
    private bool adaptiveIsRotation;
    private string adaptiveRetired;
    private string adaptiveSupersededStarter;
    private long adaptiveStatisticsGeneration;
    private long adaptiveConfigurationGeneration;
    private long configurationGeneration;
    private string adaptiveVoiceSignature;
    private (string Voice, string Endpoint, string Model) adaptiveJobProfile;
    private readonly AdaptiveRetry adaptiveRetry = new();
    private readonly AdaptiveCapacity adaptiveCapacity = new();
    private readonly AdaptiveRetry adaptiveBatchRetry = new();
    private readonly AdaptiveBatchDrafts adaptiveBatchDrafts = new();
    private Task<(AdaptiveBatchTarget[] Blocked, (AdaptiveBatchTarget Target, BaseVoiceLine[] Lines)[] Drafts, int Requested)> adaptiveBatch;
    private CancellationTokenSource adaptiveBatchStop;
    private BaseVoiceCache baseVoiceCache;
    private IReadOnlyList<BaseVoiceLine> baseVoiceLines = Array.Empty<BaseVoiceLine>();
    private string starterDirectory;
    private StarterDrafts starterDrafts;
    private Task<BaseVoiceLine[][]> starterWriting;
    private AdaptiveWritingTask[] starterTasks;
    private CancellationTokenSource starterStop;
    private readonly AdaptiveRetry starterRetry = new();
    private readonly AdaptiveRetry starterVoiceRetry = new();
    private readonly HashSet<string> starterAudioTried = new(StringComparer.Ordinal);
    private readonly HashSet<string> starterAudioReady = new(StringComparer.Ordinal);
    private string starterAudioInFlight;
    private bool starterVoicePaused;
    private bool starterWriterPaused;
    private string starterMessage;
    private ReadyStarterProfile lastReadyStarters;
    private string starterStyle;
    private string requestedVoiceSignature;
    private ModelChoice requestedVoiceChoice;
    private ModelChoice retainedMatchVoice;
    private string retainedMatchVoiceKey;
    private bool voiceGenerationEnabled;
    private HttpClient speechHttp;
    private DoubaoSpeechClient speech;
    private BaseVoiceRun readingVoice;
    private Task<(string Key, RecordingCatalog Catalog, bool StarterComplete)?> readingPreviousVoice;
    private RecordingCatalog requestedVoiceLibrary;
    private readonly Dictionary<(int Index, int Clock), string> reportedScorers = new();
    private MatchPlayer[] roster = Array.Empty<MatchPlayer>();
    private FixtureDisplayNames? fixtureText;
    private LiveSpeechAudio liveSpeech;
    private LiveSpeechAudio pendingLiveSpeech;
    private readonly PlaybackTimeline playbackTimeline = new();
    private int namedTraceCount;
    private int unnamedTraceCount;
    private AudioClip.PCMReaderCallback livePcmReader;
    private bool liveIntroductionEnteredPlay;
    private readonly Dictionary<LiveScene, string> lastLiveLines = new();
    private readonly Dictionary<LiveScene, long> liveDraftAttempts = new();
    private (long Revision, long Configuration)? liveDraftScan;
    private long liveDraftConfiguration;
    private LiveLineLibrary liveLineLibrary;

    private sealed record LiveDraftTarget(LiveScene Scene, string Retire, string RotationKey, int Count);

    private Task<BaseVoiceLine[][]> liveDraft;
    private LiveDraftTarget[] liveDraftTargets;
    private LiveDraftTarget[] liveDraftMissing = Array.Empty<LiveDraftTarget>();
    private readonly List<LiveDraftTarget> liveDraftRemaining = new();
    private bool retryingLiveDraft;

    private CancellationTokenSource liveDraftStop;
    private (long Configuration, long Voice, long Revision) liveDraftRequest;
    private (int Home, int Away) liveScore;
    private float liveSpeed;
    private readonly TacticalCommentary tactics = new();
    private CancellationTokenSource tacticalCancellation;
    private Task<string> tacticalRequest;
    private float tacticalRequestedAt = float.NegativeInfinity;
    private (string Phase, int Home, int Away, int Observations, int StatisticsRevision)? tacticalInput;
    private readonly TacticalTeamStatisticsReader tacticalStatisticsReader = new();
    private float nextTacticalStatisticsRead;
    private string speakingTacticalPhase;
    private bool tacticalOpportunity;
    private (long Fixture, IntPtr Controller) budgetMatch;
    private float nextBudgetRead;
    private string budgetStatus;
    private MatchStreamingBudget tacticalBudget;
    private ModelChoice StreamVoice
    {
        get
        {
            if (configuration?.Enabled != true)
                return null;
            var activeKey = voiceLock.ActiveVoiceKey;
            if (voiceGenerationEnabled && (activeKey == null || activeKey == BaseVoiceCache.VoiceKey(requestedVoiceSignature)))
                return requestedVoiceChoice;
            return retainedMatchVoice;
        }
    }

    private bool CanStream => StreamVoice != null;

    [HideFromIl2Cpp]
    private ModelChoice ReadTacticalVoice()
    {
        if (configuration?.Enabled != true)
            return null;
        if (voiceGenerationEnabled && requestedVoiceSignature != null &&
            voiceLock.HasLockedRecordingsFor(BaseVoiceCache.VoiceKey(requestedVoiceSignature)))
            return requestedVoiceChoice;
        return voiceLock.HasLockedRecordingsFor(retainedMatchVoiceKey) ? retainedMatchVoice : null;
    }
    private string voiceMessage;
    private string adaptiveVoiceMessage;
    private bool adaptivePaused;
    private readonly HashSet<string> reportedSignals = new(StringComparer.Ordinal);
    private PlaybackLog playbackLog;
    private string configPath;
    private PluginConfiguration configuration;
    private string configMessage;
    private bool panelOpen;
    private UIDocument settingsHost;
    private VisualElement settingsPanel;
    private Font settingsFont;
    private FontDefinition settingsFontDefinition;
    private Label settingsVoiceStatus;
    private Label settingsSaveStatus;
    private Label textField;
    private Label voiceField;
    private VisualElement textColumn;
    private VisualElement voiceColumn;
    private VisualElement choicesPanel;
    private ModelChoices? expandedDropdown;
    private readonly List<(Label Label, ModelChoice Choice)> visibleChoices = new();
    private Label previousChoicePage;
    private Label nextChoicePage;
    private int choicePage;

    private AudioSource speaker;
    private AudioClip playingClip;
    private RecordingSelection playingSelection;
    private readonly RecentCommentary recentCommentary = new();
    private FMMatchUIComponent matchView;
    private bool competitionReadFailed;
    private bool lineupVisible;
    private float nextLineupScan;
    private float nextLineupObjectScan;
    private GameObject lineupObject;
    private float nextFixtureNameScan;
    private float nextRosterScan;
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
        playbackLog.Write(FormattableString.Invariant($"插件已加载，{DateTimeOffset.UtcNow:O}"));
        repetitionStore = new RepetitionStore(Path.Combine(directory, "repetition-history"));
        starterDirectory = Path.Combine(directory, "starter-drafts");
        lastReadyStarters = ReadLastStarterProfile();
        liveLineLibrary = lastReadyStarters == null
            ? new LiveLineLibrary(Path.Combine(directory, "live-lines.json"), packagedFallback: false)
            : new StarterDrafts(starterDirectory, lastReadyStarters.DraftKey).Live;
        transcriptHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
        {
            Timeout = TimeSpan.FromSeconds(45),
            MaxResponseContentBufferSize = 64 * 1024,
        };
        transcriptClient = new VoiceTranscriptClient(transcriptHttp);
        baseVoiceCache = new BaseVoiceCache(Path.Combine(directory, "voice-cache"), verifyTranscript: VerifyRecordingText);
        speechHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(25),
            MaxResponseContentBufferSize = 4 * 1024 * 1024,
        };
        speech = new DoubaoSpeechClient(speechHttp, usage =>
        {
            var type = usage.Purpose switch
            {
                SpeechPurpose.Starter => "打底",
                SpeechPurpose.Adaptive => "普通补录",
                SpeechPurpose.Streaming => "流式",
                _ => "整句录音",
            };
            modelLog.Enqueue(usage.Result == null
                ? $"豆包用量：发起，{usage.RequestId}，{type}，{usage.Characters} 估算计费字符"
                : $"豆包用量：结束，{usage.RequestId}，{type}，{usage.Result}");
            if (usage.Diagnostic != null)
                modelLog.Enqueue($"豆包错误：{usage.RequestId}，{type}，{usage.Diagnostic}");
        });
        adaptiveWriter = new TextModelClient(speechHttp, (input, output) =>
            modelLog.Enqueue($"写词用量：输入 {input} 词元，输出 {output} 词元。"));
        voiceLock = new MatchVoiceLock(recordings, baseVoiceCache.RememberLastVoice);
        readingPreviousVoice = Task.Run(ReadPreviousStarters);
        commentary = new MatchCommentary(
            (cue, reason) => Record($"未播放：{cue.Scene}，{cue.Source}，{cue.Clock}，{reason}"),
            reportMissing: cue => RegisterMissingRecording(cue, false),
            reportDedicatedMissing: RegisterMissingRecording,
            reportTrendQueued: cue =>
            {
                if (cue.Scene != CommentaryScene.TacticalAnalysis)
                {
                    tacticalOpportunity = true;
                    tactics.ObserveTrend(cue);
                }
                Record(playbackTimeline.Note(cue, cue.QueuedAt, DateTimeOffset.UtcNow, "入队", "组 走势"));
            });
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
            while (modelLog.TryDequeue(out var modelEntry))
                Record(modelEntry);
            var now = Time.unscaledTime;
            if (speaker != null && !speaker.isPlaying && liveSpeech?.Started != true)
            {
                recentCommentary.MarkEnded(now);
                var ended = playbackTimeline.End(now, DateTimeOffset.UtcNow, "播完");
                if (ended != null)
                    Record(ended);
            }
            try
            {
                UpdateSettingsPanel();
            }
            catch (Exception error)
            {
                CloseSettingsPanel();
                Record($"无法打开解说设置：{error.GetType().Name}，可再次按 F8 重试。");
            }
            PublishReadVoice(now);
            ObserveRepetitionVoice();
            UpdateAdaptiveVoice(now);
            UpdateStarterPreparation(now);
            UpdateLiveDrafts();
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
    private void ResetAdaptiveConfiguration()
    {
        liveDraftStop?.Cancel();
        liveDraftConfiguration++;
        liveDraftAttempts.Clear();
        liveDraftMissing = Array.Empty<LiveDraftTarget>();
        liveDraftRemaining.Clear();
        liveDraftScan = null;
        adaptivePaused = false;
        adaptiveVoiceMessage = null;
        adaptiveRetry.Reset();
        adaptiveBatchRetry.Reset();
        var voice = configuration?.SelectedVoice;
        var writer = configuration?.SelectedTextModel;
        var requestSettings = (configuration?.Enabled == true, StarterVoiceSignature(voice), voice?.ApiKey,
            writer?.Endpoint, writer?.Model, writer?.ApiKey, configuration?.VoiceTranscriptEndpoint, configuration?.CommentaryStyle);
        if (adaptiveRequestSettings != requestSettings)
        {
            configurationGeneration++;
            StopStarterWriting();
            starterWriterPaused = false;
            starterRetry.Reset();
            DiscardUnplayedAnalysis();
            tacticalInput = null;
            adaptiveJobStop?.Cancel();
            repeatPlanningStop?.Cancel();
            ResetAdaptiveBatch();
            adaptiveAudioRejected.Clear();
            adaptiveDraft = null;
            adaptivePrepared = null;
        }
        if (repeatPlanningStop != null && (repeatPlanInput.Window != configuration?.RepeatWindowMatches ||
            repeatPlanInput.Target != configuration?.SentencePlaysPerMatch ||
            repeatPlanInput.CrossWindow != configuration?.CrossMatchWindow ||
            repeatPlanInput.Share != configuration?.CrossMatchRepeatRatio ||
            repeatPlanInput.Gap != configuration?.CrossMatchRotationGap))
            repeatPlanningStop.Cancel();
        adaptiveRequestSettings = requestSettings;
        adaptiveCapacity.Reset(StarterVoiceSignature(voice), writer?.Endpoint, writer?.Model);
    }

    [HideFromIl2Cpp]
    private void ReadSelectedVoice(bool refresh = false)
    {
        var switchedDrafts = SelectStarterProfile();
        ResetAdaptiveConfiguration();
        if (refresh)
            StopStarterWriting();
        repetition.Window = configuration?.RepeatWindowMatches ?? 5;
        repetition.CrossMatchWindow = configuration?.CrossMatchWindow ?? 6;
        baseVoiceCache.SetGeneralCapacity((configuration?.VoiceLibraryCapacityMb ??
            PluginConfiguration.DefaultVoiceLibraryCapacityMb) * 1_000_000L);
        var choice = configuration?.SelectedVoice;
        var signature = StarterVoiceSignature(choice);
        var generate = configuration?.Enabled == true && choice?.Provider == DoubaoSpeechClient.Provider &&
            choice.ApiKey.Length > 0;
        if (!switchedDrafts && signature == requestedVoiceSignature && choice?.ApiKey == requestedVoiceChoice?.ApiKey &&
            generate == voiceGenerationEnabled &&
            (readingVoice != null || !refresh && voiceMessage != null))
            return;
        if (retainedMatchVoice == null && voiceGenerationEnabled && requestedVoiceSignature != null &&
            voiceLock.ActiveVoiceKey == BaseVoiceCache.VoiceKey(requestedVoiceSignature))
        {
            retainedMatchVoice = requestedVoiceChoice;
            retainedMatchVoiceKey = voiceLock.ActiveVoiceKey;
        }
        requestedVoiceSignature = signature;
        requestedVoiceChoice = choice;
        voiceGenerationEnabled = generate;
        starterAudioReady.Clear();
        starterAudioTried.Clear();
        starterAudioInFlight = null;
        starterVoicePaused = false;
        starterWriterPaused = false;
        starterRetry.Reset();
        starterVoiceRetry.Reset();
        readingVoice?.Dispose();
        roster = Array.Empty<MatchPlayer>();
        fixtureText = null;
        if (signature == null)
        {
            readingVoice = null;
            voiceMessage = null;
            return;
        }
        voiceMessage = generate ? "正在后台准备打底语音。" : "正在读取本机打底语音。";
        Record(voiceMessage);
        adaptiveInventoryRevision++;
        requestedVoiceLibrary = new RecordingCatalog(System.Random.Shared, shareStarterRecordings: true);
        readingVoice = new BaseVoiceRun(baseVoiceCache, signature, baseVoiceLines,
            includeAdaptive: true);
    }

    [HideFromIl2Cpp]
    private void PublishReadVoice(float now)
    {
        if (readingPreviousVoice?.IsCompleted == true)
        {
            var completedPrevious = readingPreviousVoice;
            readingPreviousVoice = null;
            if (completedPrevious.IsCompletedSuccessfully && completedPrevious.Result is { } previous)
            {
                voiceLock.RestoreFallback(previous.Key, previous.Catalog, complete: previous.StarterComplete);
                if (previous.StarterComplete)
                    Record("已读取旧库打底，准备完成前继续使用。");
            }
            else
                _ = completedPrevious.Exception;
        }
        if (readingVoice == null)
            return;
        var finished = readingVoice.Completion.IsCompleted;
        if (readingVoice.DrainInto(requestedVoiceLibrary, (line, recording) =>
            {
                if (!recording.Adaptive && line.Position != null)
                    starterAudioReady.Add(line.Position);
                PublishToMatch(line, recording);
            }) is { } progress)
        {
            var ready = starterAudioReady.Count;
            if (progress.Failure == VoiceServiceFailure.TryAgain && starterAudioInFlight != null)
            {
                starterVoicePaused = starterVoiceRetry.Failed(now);
                starterAudioTried.Remove(starterAudioInFlight);
            }
            else if (progress.Failure is { } failure && failure != VoiceServiceFailure.InvalidAudio)
                starterVoicePaused = true;
            else if (progress.Failure == null && starterAudioInFlight != null && starterAudioReady.Contains(starterAudioInFlight))
                starterVoiceRetry.Reset();
            voiceLock.Offer(requestedVoiceSignature, requestedVoiceLibrary, complete: StarterProfileReady);
            if (ready == StarterDrafts.OrdinaryCount && starterDrafts != null)
                RememberReadyStarterProfile();
            voiceMessage = progress.Failure switch
            {
                VoiceServiceFailure.InvalidCredentials => "配音密钥无效，请检查配置。",
                VoiceServiceFailure.NoBalance => "配音额度不足，已保留准备好的语音。",
                VoiceServiceFailure.TryAgain => "暂时连不上配音服务，已保留准备好的语音。",
                VoiceServiceFailure.InvalidRequest => "请检查豆包语音合成 3.0 是否已开通，以及音色是否属于当前项目。",
                VoiceServiceFailure.InvalidAudio => $"打底语音已就绪 {ready}/{StarterDrafts.OrdinaryCount} 条，部分录音未通过检查。",
                VoiceServiceFailure.TranscriptUnavailable => "本机原文核对服务不可用，暂停生成，已有录音可继续使用。",
                VoiceServiceFailure.Storage => "无法保存打底语音。",
                VoiceServiceFailure.Capacity => "通用语音库空间不足，已有打底仍可使用。",
                _ when ready < StarterDrafts.OrdinaryCount && voiceGenerationEnabled => $"正在准备打底语音 {ready}/{StarterDrafts.OrdinaryCount} 条。",
                _ when ready < StarterDrafts.OrdinaryCount => $"已准备 {ready}/{StarterDrafts.OrdinaryCount} 条，请检查模型配置。",
                _ => $"打底语音已就绪 {ready}/{StarterDrafts.OrdinaryCount} 条。",
            };
            if (progress.Failure.HasValue || ready == StarterDrafts.OrdinaryCount || !voiceGenerationEnabled)
                Record($"{voiceMessage} 本次新生成 {progress.Generated} 条，复用 {progress.Ready - progress.Generated} 条。");
        }
        if (!finished)
            return;
        var completed = readingVoice;
        readingVoice = null;
        starterAudioInFlight = null;
        if (completed.Completion.IsFaulted)
        {
            voiceMessage = "无法读取打底语音。";
            Record(voiceMessage);
        }
        completed.Dispose();
    }

    [HideFromIl2Cpp]
    private ReadyStarterProfile ReadLastStarterProfile()
    {
        try
        {
            var path = Path.Combine(starterDirectory, "last-ready.json");
            var ready = File.Exists(path) ? System.Text.Json.JsonSerializer.Deserialize<ReadyStarterProfile>(File.ReadAllBytes(path)) : null;
            return IsLibraryKey(ready?.DraftKey) && IsLibraryKey(ready?.VoiceKey) ? ready : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }

        static bool IsLibraryKey(string value) => value?.Length == 64 && value.All(Uri.IsHexDigit);
    }

    [HideFromIl2Cpp]
    private (string Key, RecordingCatalog Catalog, bool StarterComplete)? ReadPreviousStarters() =>
        baseVoiceCache.ReadLastVoice(lastReadyStarters == null ? Array.Empty<BaseVoiceLine>() :
            new StarterDrafts(starterDirectory, lastReadyStarters.DraftKey).Ordinary, includeLegacy: true,
            readyVoiceKey: lastReadyStarters?.VoiceKey);

    [HideFromIl2Cpp]
    private bool SelectStarterProfile()
    {
        var writer = configuration?.SelectedTextModel;
        var style = configuration?.CommentaryStyle;
        var key = string.IsNullOrWhiteSpace(writer?.Endpoint) || string.IsNullOrWhiteSpace(writer.Model)
            ? null : starterDrafts != null && starterStyle == style ? starterDrafts.Key :
                StarterDrafts.ResolveKey(starterDirectory, writer, configuration.TextModels, style, lastReadyStarters);
        starterStyle = style;
        if (key == starterDrafts?.Key)
        {
            if (key == null)
                starterMessage = "请配置写词模型，首次准备将自动开始。";
            return false;
        }
        StopStarterWriting();
        starterDrafts = key == null ? null : new StarterDrafts(starterDirectory, key);
        baseVoiceLines = starterDrafts?.Ordinary ?? Array.Empty<BaseVoiceLine>();
        if (starterDrafts != null && (lastReadyStarters?.DraftKey == key ||
            !StarterDrafts.LiveScenes.Any(scene => liveLineLibrary.Lines(scene).Length > 0)))
            liveLineLibrary = starterDrafts.Live;
        starterRetry.Reset();
        return true;
    }

    [HideFromIl2Cpp]
    private void StopStarterWriting()
    {
        starterStop?.Cancel();
        if (starterWriting != null)
        {
            var stop = starterStop;
            _ = starterWriting.ContinueWith(task =>
            {
                _ = task.Exception;
                stop?.Dispose();
            }, TaskScheduler.Default);
        }
        else
            starterStop?.Dispose();
        starterStop = null;
        starterWriting = null;
        starterTasks = null;
    }

    [HideFromIl2Cpp]
    private void RememberReadyStarterProfile()
    {
        if (!StarterProfileReady)
            return;
        var ready = new ReadyStarterProfile(starterDrafts.Key, BaseVoiceCache.VoiceKey(requestedVoiceSignature), starterStyle);
        if (ready == lastReadyStarters)
            return;
        voiceLock.Offer(requestedVoiceSignature, requestedVoiceLibrary, complete: true);
        StarterDrafts.Write(Path.Combine(starterDirectory, "last-ready.json"), ready);
        lastReadyStarters = ready;
        Record("首批普通与流式解说均已准备完成。");
    }

    private bool StarterProfileReady => starterDrafts != null && starterAudioReady.Count == StarterDrafts.OrdinaryCount &&
        starterDrafts.LiveWords == StarterDrafts.LiveScenes.Length * StarterDrafts.LinesPerLiveScene;

    [HideFromIl2Cpp]
    private string StarterVoiceSignature(ModelChoice voice) => voice == null ? null :
        StarterDrafts.VoiceSignature(voice.VoiceSignature, starterDrafts?.Key);

    [HideFromIl2Cpp]
    private void UpdateStarterPreparation(float now)
    {
        if (starterDrafts == null)
            return;
        var current = starterDrafts;
        if (starterWriting?.IsCompleted == true)
        {
            var added = 0;
            try
            {
                if (starterWriting.IsCompletedSuccessfully)
                    added = current.Publish(starterTasks, starterWriting.Result);
                else if (starterWriting.Exception?.GetBaseException() is HttpRequestException http &&
                    http.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden or
                        System.Net.HttpStatusCode.PaymentRequired)
                    starterWriterPaused = true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Record("无法保存首批解说文稿。");
            }
            starterStop.Dispose();
            starterStop = null;
            starterWriting = null;
            starterTasks = null;
            if (added == 0)
            {
                starterRetry.Failed(now);
                starterMessage = starterWriterPaused ? "写词服务拒绝请求，请检查密钥或额度，已保存合格文稿。" :
                    "写词暂未返回有效内容，已保存合格文稿。";
            }
            else
            {
                starterRetry.Reset();
                baseVoiceLines = current.Ordinary;
                starterMessage = null;
            }
        }
        if (!voiceGenerationEnabled || requestedVoiceSignature == null)
        {
            starterMessage = "请配置配音模型，首次准备将自动开始。";
            return;
        }
        var ready = starterAudioReady.Count;
        RememberReadyStarterProfile();
        if (starterMessage == null || !starterRetry.HasFailures)
            starterMessage = $"普通文稿 {current.Words}/{StarterDrafts.OrdinaryCount}，录音 {ready}/{StarterDrafts.OrdinaryCount}，" +
                $"流式文稿 {current.LiveWords}/{StarterDrafts.LiveScenes.Length * StarterDrafts.LinesPerLiveScene}。";
        var voiceKey = BaseVoiceCache.VoiceKey(requestedVoiceSignature);
        if (!starterVoicePaused && starterVoiceRetry.MayAttempt(now) && readingVoice == null && adaptiveJob == null)
        {
            var urgentAudio = missingAudio.Next(voiceKey, current.IsStarterPosition)?.Position;
            var waiting = baseVoiceLines.Where(line => !starterAudioReady.Contains(line.Position) &&
                !starterAudioTried.Contains(line.Position)).OrderByDescending(line => line.Position == urgentAudio).FirstOrDefault();
            if (waiting.Position != null)
            {
                starterAudioTried.Add(waiting.Position);
                starterAudioInFlight = waiting.Position;
                var choice = requestedVoiceChoice;
                readingVoice = new BaseVoiceRun(baseVoiceCache, requestedVoiceSignature, new[] { waiting },
                    (line, token) => SynthesizeChecked(choice, line, token, SpeechPurpose.Starter));
            }
        }
        if (starterWriterPaused || starterWriting != null || adaptiveJob != null || adaptiveBatch != null || liveDraft != null ||
            !starterRetry.MayAttempt(now) ||
            current.Words == StarterDrafts.OrdinaryCount &&
            current.LiveWords == StarterDrafts.LiveScenes.Length * StarterDrafts.LinesPerLiveScene)
            return;
        var writer = configuration.SelectedTextModel;
        var style = configuration.CommentaryStyle;
        var urgent = missingAudio.Next(voiceKey, current.IsUnwrittenStarter)?.Position;
        starterTasks = current.Next(urgent);
        if (starterTasks.Length == 0)
            return;
        starterStop = CancellationTokenSource.CreateLinkedTokenSource(adaptiveStop.Token);
        var tasks = starterTasks;
        var token = starterStop.Token;
        starterWriting = TraceWriting($"首批文稿写词（{tasks.Sum(task => task.Count)} 条）",
            () => AdaptiveLineWriter.WriteAsync(adaptiveWriter, writer, tasks, token, immediate: urgent != null, style: style));
    }

    private void UpdateSettingsPanel()
    {
        var keyboard = Keyboard.current;
        if (keyboard != null && keyboard.f8Key.wasPressedThisFrame)
        {
            if (panelOpen)
                CloseSettingsPanel();
            else
            {
                LoadConfiguration(refreshVoice: true);
                panelOpen = OpenSettingsPanel();
            }
        }
        else if (panelOpen && keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            CloseSettingsPanel();

        if (!panelOpen)
            return;
        if (settingsHost == null || settingsHost.WasCollected || settingsPanel.WasCollected || settingsPanel.panel == null)
        {
            CloseSettingsPanel();
            return;
        }

        var progress = starterMessage == null ? "" : Environment.NewLine + starterMessage;
        SetSettingsText(settingsVoiceStatus, (adaptiveVoiceMessage ?? voiceMessage ?? $"已加载 {recordings.Count} 条本机测试录音") + progress);
        SetSettingsText(settingsSaveStatus, configMessage);
        var mouse = Mouse.current;
        if (mouse == null || !mouse.leftButton.wasPressedThisFrame || configuration == null)
            return;
        var bounds = settingsHost.rootVisualElement.worldBound;
        var cursor = mouse.position.ReadValue();
        var point = new Vector2(bounds.x + cursor.x * bounds.width / Screen.width,
            bounds.y + (Screen.height - cursor.y) * bounds.height / Screen.height);

        if (textField.worldBound.Contains(point))
            ToggleSettingsChoices(ModelChoices.Text);
        else if (voiceField.worldBound.Contains(point))
            ToggleSettingsChoices(ModelChoices.Voice);
        else if (expandedDropdown.HasValue)
            ClickSettingsChoice(point);
    }

    private bool OpenSettingsPanel()
    {
        var host = Resources.FindObjectsOfTypeAll<UIDocument>()
            .Where(document => document != null && document.isActiveAndEnabled && document.rootVisualElement?.panel != null)
            .OrderByDescending(document => document.sortingOrder)
            .FirstOrDefault();
        if (host == null)
        {
            Record("游戏界面尚未就绪，无法打开解说设置。");
            return false;
        }

        settingsHost = host;
        LoadSettingsFont();
        settingsPanel = new VisualElement();
        settingsPanel.style.position = Position.Absolute;
        settingsPanel.style.left = 24;
        settingsPanel.style.top = 70;
        settingsPanel.style.width = 380;
        settingsPanel.style.paddingLeft = 12;
        settingsPanel.style.paddingRight = 12;
        settingsPanel.style.paddingTop = 9;
        settingsPanel.style.paddingBottom = 9;
        settingsPanel.style.backgroundColor = new Color(0.07f, 0.08f, 0.10f);
        settingsPanel.Add(SettingsLabel("FM AI解说员", 24));
        settingsVoiceStatus = SettingsLabel("", 22);
        settingsPanel.Add(settingsVoiceStatus);

        var fields = new VisualElement();
        fields.style.flexDirection = FlexDirection.Row;
        fields.style.justifyContent = Justify.SpaceBetween;
        textColumn = AddSettingsColumn(fields, "写词", out textField);
        voiceColumn = AddSettingsColumn(fields, "配音", out voiceField);
        settingsPanel.Add(fields);
        settingsSaveStatus = SettingsLabel("", 22);
        settingsPanel.Add(settingsSaveStatus);
        UpdateSettingsSelections();
        host.rootVisualElement.Add(settingsPanel);
        Record("解说设置面板已打开。");
        return true;
    }

    [HideFromIl2Cpp]
    private VisualElement AddSettingsColumn(VisualElement row, string title, out Label field)
    {
        var column = new VisualElement();
        column.style.width = 172;
        column.Add(SettingsLabel(title, 22));
        field = SettingsRow("");
        column.Add(field);
        row.Add(column);
        return column;
    }

    private void CloseSettingsPanel()
    {
        CloseSettingsChoices();
        if (settingsPanel != null && !settingsPanel.WasCollected && settingsPanel.parent != null)
            settingsPanel.RemoveFromHierarchy();
        settingsPanel = null;
        settingsHost = null;
        panelOpen = false;
    }

    private void UpdateSettingsSelections()
    {
        var text = configuration?.SelectedTextModel?.Name ?? "未选择";
        var voice = configuration?.SelectedVoice?.Name ?? "未选择";
        SetSettingsText(textField, text + "  ▼");
        SetSettingsText(voiceField, voice + "  ▼");
    }

    private void ToggleSettingsChoices(ModelChoices kind)
    {
        var alreadyOpen = expandedDropdown == kind;
        CloseSettingsChoices();
        if (!alreadyOpen)
            ShowSettingsChoices(kind, 0);
    }

    private void CloseSettingsChoices()
    {
        if (choicesPanel != null && !choicesPanel.WasCollected)
            choicesPanel.RemoveFromHierarchy();
        choicesPanel = null;
        expandedDropdown = null;
        visibleChoices.Clear();
        previousChoicePage = nextChoicePage = null;
    }

    private void ShowSettingsChoices(ModelChoices kind, int page)
    {
        expandedDropdown = kind;
        choicePage = page;
        choicesPanel = new VisualElement();
        var choices = kind == ModelChoices.Text ? configuration.TextModels : configuration.VoiceProfiles;
        var selected = kind == ModelChoices.Text ? configuration.ActiveTextModel : configuration.ActiveVoiceProfile;
        var start = page * SettingsChoicesPerPage;
        var end = Math.Min(start + SettingsChoicesPerPage, choices.Count);
        for (var i = start; i < end; i++)
        {
            var choice = choices[i];
            var name = choices.Count(other => other.Name == choice.Name) == 1 ? choice.Name : $"{choice.Name}（{choice.Id}）";
            var label = SettingsRow((selected == choice.Id ? "✓ " : "  ") + name);
            choicesPanel.Add(label);
            visibleChoices.Add((label, choice));
        }
        if (choices.Count == 0)
            choicesPanel.Add(SettingsLabel("请在配置文件中添加选项", 28));
        if (page > 0)
        {
            previousChoicePage = SettingsRow("上一页");
            choicesPanel.Add(previousChoicePage);
        }
        if (end < choices.Count)
        {
            nextChoicePage = SettingsRow("下一页");
            choicesPanel.Add(nextChoicePage);
        }
        (kind == ModelChoices.Text ? textColumn : voiceColumn).Add(choicesPanel);
    }

    [HideFromIl2Cpp]
    private void ClickSettingsChoice(Vector2 point)
    {
        var kind = expandedDropdown.Value;
        foreach (var (label, choice) in visibleChoices)
        {
            if (!label.worldBound.Contains(point))
                continue;
            try
            {
                configuration = PluginConfiguration.Select(configPath, kind, choice.Id);
                ReadSelectedVoice();
                configMessage = "已保存当前选择。";
                UpdateSettingsSelections();
            }
            catch (Exception)
            {
                configMessage = "选择未保存，请检查配置文件。";
            }
            CloseSettingsChoices();
            return;
        }

        if (previousChoicePage?.worldBound.Contains(point) == true)
        {
            CloseSettingsChoices();
            ShowSettingsChoices(kind, choicePage - 1);
        }
        else if (nextChoicePage?.worldBound.Contains(point) == true)
        {
            CloseSettingsChoices();
            ShowSettingsChoices(kind, choicePage + 1);
        }
        else if (!choicesPanel.worldBound.Contains(point))
            CloseSettingsChoices();
    }

    [HideFromIl2Cpp]
    private Label SettingsLabel(string text, int height)
    {
        var label = new Label(text);
        label.style.height = height;
        label.style.fontSize = 15;
        label.style.color = Color.white;
        if (settingsFontDefinition is not null)
        {
            try
            {
                label.style.unityFontDefinition = settingsFontDefinition;
            }
            catch (Exception error)
            {
                settingsFontDefinition = null;
                Record($"无法应用解说设置字体：{error.GetType().Name}。");
            }
        }
        return label;
    }

    [HideFromIl2Cpp]
    private Label SettingsRow(string text)
    {
        var label = SettingsLabel(text, 32);
        label.style.paddingLeft = 8;
        label.style.paddingTop = 5;
        label.style.marginBottom = 1;
        label.style.backgroundColor = new Color(0.18f, 0.20f, 0.24f);
        return label;
    }

    [HideFromIl2Cpp]
    private void LoadSettingsFont()
    {
        if (settingsFont != null)
            return;
        try
        {
            settingsFont = Font.CreateDynamicFontFromOSFont("Microsoft YaHei", 16);
            if (settingsFont == null)
                settingsFont = Font.CreateDynamicFontFromOSFont("SimHei", 16);
            if (settingsFont != null)
                settingsFontDefinition = FontDefinition.FromFont(settingsFont);
        }
        catch (Exception error)
        {
            Record($"无法加载解说设置字体：{error.GetType().Name}，使用游戏默认字体。");
        }
    }

    [HideFromIl2Cpp]
    private static void SetSettingsText(Label label, string text)
    {
        if (label.text != text)
            label.text = text;
    }

    private void Poll(float now)
    {
        nextPoll = now + (liveSpeech != null || pendingLiveSpeech != null ? 0.05f : 0.25f);
        if (matchView == null || !matchView.gameObject.activeInHierarchy)
        {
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
            lineupObject = null;
            nextLineupObjectScan = 0;
            var observedFixture = ReadFixtureId(out var observedController);
            var closing = KeepClosingAcrossViewChange(observedFixture, observedController);
            if (matchView == null && closing)
                return;
            if (matchView == null && IsOpeningIntroductionPlaying() &&
                MultiplayerManager.Exists() && MultiplayerManager.Instance.GameState == GameState.Match)
            {
                if (liveSpeech != null)
                    AdvanceLiveSpeech(now);
                return;
            }
            if (!closing && (matchView == null || !IsOpeningIntroductionPlaying()) &&
                speaker != null && speaker.isPlaying && fadeStarted < 0f)
                Fade(now);
            if (matchView == null)
            {
                if (budgetMatch != default)
                    ResetTacticalMatch();
                EndLiveSpeech("离开比赛");
                ClearFormAtMainMenu();
                nextPoll = now + 1f;
                return;
            }
        }

        var matchId = ReadFixtureId(out var matchController);
        var frame = matchView.m_currentMatchFrame;
        if (frame == null)
        {
            var lineup = ReadLineup(now);
            if (lineup || matchId > 0)
            {
                var startsAgain = lineup && commentary.IsNewLiveOpening(0, 0, 0, MatchMode.Idle);
                if (voiceLock.ObserveMatch(matchId, startsAgain) || startsAgain)
                {
                    ClearMatchPresentationData();
                    commentary.Reset();
                    lastLiveClock = 0;
                }
                PrepareMatchNames(now);
            }
            if (lineup)
            {
                var competition = ReadCompetition();
                ObservePlayback(new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), competition, true,
                    aggregate: ReadAggregateScore(now, competition), weather: ReadWeather(), fixtureText: fixtureText), now);
            }
            else if (IsOpeningIntroductionPlaying() || KeepClosingAcrossViewChange(matchId, matchController))
            {
                if (liveSpeech != null)
                    AdvanceLiveSpeech(now);
            }
            else
            {
                if (speaker != null && speaker.isPlaying && fadeStarted < 0f)
                    Fade(now);
                EndLiveSpeech("离开赛前画面");
            }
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
        var gameSpeed = MathF.Round(frame.CurrentPlaybackSpeed, 2);
        var keepTacticalTiming = Math.Abs((long)frame.CurrentTimeSlice - lastLiveClock) < 250 &&
            MatchCommentary.CanUseTacticalPlaybackSpeed(mode, gameSpeed,
                mode == MatchMode.Highlights ? ReadNormalHighlightSpeed() : null);
        var atLineup = MatchCommentary.CanStillBeAtLineup(frame.CurrentTimeSlice, mode) && ReadLineup(now);
        if (liveSpeech != null || pendingLiveSpeech != null)
        {
            var jumped = Math.Abs((long)frame.CurrentTimeSlice - lastLiveClock) >= 250;
            var protectedIntroduction = IsOpeningIntroductionPlaying();
            if (MatchCommentary.ShouldStopLiveForMotion(mode, jumped, gameSpeed > liveSpeed + 0.1f,
                protectedIntroduction, liveIntroductionEnteredPlay))
                EndLiveSpeech(jumped ? "比赛跳转" : "比赛加速");
            else if (protectedIntroduction && !liveIntroductionEnteredPlay && mode == MatchMode.Highlights)
            {
                liveIntroductionEnteredPlay = true;
                liveSpeed = gameSpeed;
            }
        }
        if (mode != MatchMode.Replay)
            lastLiveClock = frame.CurrentTimeSlice;
        if (reportedPlayback is not { } previousPlayback || previousPlayback.Mode != gameMode ||
            !Mathf.Approximately(previousPlayback.Speed, gameSpeed))
        {
            reportedPlayback = (gameMode, gameSpeed);
            Record(FormattableString.Invariant($"比赛播放状态：{gameMode}，速度 {gameSpeed:0.##}，{frame.CurrentTimeSlice}"));
        }
        PrepareMatchNames(now);
        ObserveTacticalBudget(matchId, matchController, now);
        var signals = ReadSignals(frame, terminalOnly: mode != MatchMode.Highlights);
        foreach (var signal in signals)
            if (reportedSignals.Add(signal.Code))
                Record($"已读到比赛事件：{signal.Code}，{signal.Clock}");

        var matchCompetition = ReadCompetition();
        var needLeagueFixture = frame.CurrentTimeSlice <= 60 || signals.Any(signal => MatchSignal.IsFinalResult(signal.Code));
        var snapshot = new MatchSnapshot(frame.CurrentTimeSlice, frame.HomeGoals, frame.AwayGoals, mode, signals, matchCompetition,
            atLineup,
            frame.CurrentTimeSlice >= 22000 && ReadTrophyCutscene(now),
            mode == MatchMode.Replay ? aggregateScore : ReadAggregateScore(now, matchCompetition),
            atLineup ? ReadWeather() : "",
            needLeagueFixture ? ReadLeagueFixture() : null, fixtureText: fixtureText);
        if (tactics.Observe(snapshot))
        {
            DiscardUnplayedAnalysis();
            tacticalInput = null;
            tacticalOpportunity = false;
        }
        if (mode == MatchMode.Idle && !atLineup && frame.CurrentTimeSlice > 0 && now >= nextTacticalStatisticsRead &&
            tacticalBudget?.CanRequest == true && ReadTacticalVoice() != null)
        {
            nextTacticalStatisticsRead = now + 0.5f;
            if (tacticalStatisticsReader.Read(snapshot, matchView.m_controller) is { } statistics)
                tactics.ObserveStatistics(statistics);
        }
        if (tacticalInput is { } analysis && analysis.StatisticsRevision != tactics.CurrentStatisticsRevision(snapshot))
        {
            DiscardUnplayedAnalysis();
            tacticalInput = null;
        }
        ObservePlayback(snapshot, now, gameSpeed, keepTacticalTiming);
    }

    [HideFromIl2Cpp]
    private void ResetTacticalMatch()
    {
        CancelTacticalRequest();
        tacticalInput = null;
        tacticalRequestedAt = float.NegativeInfinity;
        tacticalStatisticsReader.Reset();
        tacticalBudget = null;
        budgetMatch = default;
        budgetStatus = null;
        nextTacticalStatisticsRead = 0;
        tacticalOpportunity = false;
        tactics.Reset();
        commentary.DiscardTactics();
        EndLiveSpeech("比赛切换");
    }

    [HideFromIl2Cpp]
    private void ClearMatchPresentationData()
    {
        if (MatchCommentary.IsFullTime(playbackTimeline.Current?.Scene))
            StopPlayback(Time.unscaledTime, "离开本场比赛");
        ResetTacticalMatch();
        presentationFixture = null;
        if (starterDrafts != null && StarterProfileReady && starterDrafts.Key == lastReadyStarters?.DraftKey)
            liveLineLibrary = starterDrafts.Live;
        retainedMatchVoice = null;
        retainedMatchVoiceKey = null;
        lastLiveLines.Clear();
        recentCommentary.Clear();
        repetition.BeginMatch();
        aggregateScore = null;
        nextAggregateScan = 0;
        trophyCutscene = null;
        nextTrophyScan = 0;
        reportedPlayback = null;
        reportedSignals.Clear();
        reportedScorers.Clear();
        roster = Array.Empty<MatchPlayer>();
        fixtureText = null;
        nextFixtureNameScan = 0;
        nextRosterScan = 0;
        requestedVoiceLibrary?.RemoveNames();
        voiceLock.ReleaseNames();
    }

    [HideFromIl2Cpp]
    private bool KeepClosingAcrossViewChange(long observedFixture, MatchPlaybackController controller)
    {
        var scene = playbackTimeline.Current?.Scene;
        if (speaker == null || !speaker.isPlaying || !MatchCommentary.IsFullTime(scene) ||
            !MatchCommentary.KeepClosing(scene, MultiplayerManager.Exists() &&
                MultiplayerManager.Instance.GameState == GameState.Match, voiceLock.MatchId, observedFixture))
            return false;
        if (controller == null || budgetMatch.Controller == IntPtr.Zero || controller.Pointer == budgetMatch.Controller)
            return true;
        var scope = tacticalStatisticsReader.ReadFixtureScope(controller);
        return scope != null && presentationFixture == MatchStreamingBudget.KeyFor(scope, observedFixture);
    }

    [HideFromIl2Cpp]
    private bool IsOpeningIntroductionPlaying() =>
        commentary.IsOpeningIntroductionPlaying(speaker != null && speaker.isPlaying) &&
        (liveSpeech == null || liveSpeech.Started);

    [HideFromIl2Cpp]
    private void ObservePlayback(MatchSnapshot snapshot, float now, float gameSpeed = 0, bool keepTacticalTiming = true)
    {
        if (!keepTacticalTiming || tacticalInput is { } timed &&
            (timed.Home != snapshot.HomeGoals || timed.Away != snapshot.AwayGoals))
            commentary.DiscardTactics();
        if (pendingLiveSpeech != null && (!CanStream || snapshot.Mode != MatchMode.Highlights))
            EndPendingLiveSpeech("播放时机已改变");
        if (liveSpeech?.Cue.Scene == CommentaryScene.TacticalAnalysis &&
            (ReadTacticalVoice() == null || !keepTacticalTiming || commentary.TacticalPhase(snapshot) != speakingTacticalPhase ||
                liveScore != (snapshot.HomeGoals, snapshot.AwayGoals)))
            EndLiveSpeech("战术数据已过时");
        else if (liveSpeech != null && liveSpeech.Cue.Scene != CommentaryScene.TacticalAnalysis &&
            (!CanStream || snapshot.Mode == MatchMode.Replay ||
            !snapshot.LineupVisible && !IsOpeningIntroductionPlaying() &&
                !commentary.CanCarryBoundaryGoal(snapshot, liveSpeech.Cue, now) &&
                (snapshot.Mode != MatchMode.Highlights || liveSpeech.Cue.LiveLine.Scene == LiveScene.Introduction) ||
            liveSpeech.Cue.LiveLine.Scene == LiveScene.Goal && liveScore != (snapshot.HomeGoals, snapshot.AwayGoals)))
            EndLiveSpeech("播放时机已改变");

        var decision = commentary.Observe(snapshot, now, liveSpeech != null || pendingLiveSpeech != null || speaker != null && speaker.isPlaying,
            cue => voiceLock.ForCue(cue, requestedVoiceSignature).HasRecording(cue), (pendingLiveSpeech ?? liveSpeech)?.Cue,
            cue => LiveSpeechTransition.CanStillStart(cue, now, liveSpeech, speaker != null ? speaker.timeSamples : 0) &&
                SelectLiveLine(cue.LiveLine, now) != null, allowTactics: tacticalBudget?.CanRequest == true);
        if (commentary.WaitingForGoalDetails(now))
            nextPoll = Math.Min(nextPoll, now + 0.05f);
        var preparingTakeover = decision.Next is { LiveLine: not null } replacement && StreamVoice != null &&
            liveSpeech is { Started: true } currentSpeech &&
            MatchCommentary.IsHighlightTakeover(currentSpeech.Cue, replacement) &&
            !decision.StopCurrent && !decision.FadeCurrent;
        if (pendingLiveSpeech != null && (decision.StopCurrent || decision.FadeCurrent || decision.Next != null))
            EndPendingLiveSpeech("比赛事件接管");
        if (liveSpeech != null)
        {
            if (LiveSpeechTransition.ShouldEndForDecision(liveSpeech.Cue, decision, preparingTakeover))
                EndLiveSpeech(decision.Next is { } challenger && MatchCommentary.IsHighlightTakeover(liveSpeech.Cue, challenger)
                    ? "更新的精彩事件接管" : "比赛事件接管");
            else
                AdvanceLiveSpeech(now);
        }
        if (decision.Next == null)
            AdvancePendingLiveSpeech(now);
        if (decision.StopCurrent && speaker != null && speaker.isPlaying)
        {
            StopPlayback(now);
            Record("按比赛信号停止当前播报。");
        }
        if (decision.FadeCurrent && fadeStarted < 0f)
            Fade(now);
        if (decision.Next is { } next)
        {
            var activeRecordings = voiceLock.ForCue(next, requestedVoiceSignature);
            ObserveRepetitionVoice();
            var tacticalCue = next.Scene == CommentaryScene.TacticalAnalysis;
            if (next.LiveLine is { } facts && (tacticalCue ? ReadTacticalVoice() : StreamVoice) is { } streamVoice)
            {
                var line = SelectLiveLine(facts, now);
                if (line == null && liveLineLibrary.Lines(facts.Scene).Length == 0)
                {
                    if (!activeRecordings.HasRecording(next))
                    {
                        commentary.ReportMissing(next);
                        commentary.MarkPlaybackFailed(speaker != null && speaker.isPlaying);
                    }
                    else if (!Play(next, activeRecordings, now, recordRepetition: true))
                        commentary.MarkPlaybackFailed(speaker != null && speaker.isPlaying);
                }
                else if (line == null)
                {
                    Record($"相邻同句已拦截：{next.Scene}，{next.Source}，{next.Clock}，跳过流式，无替代");
                    commentary.MarkPlaybackFailed(speaker != null && speaker.isPlaying);
                }
                else if (!CanUseLiveSentence(next, line))
                {
                    RegisterLiveDemand(next, line);
                    if (liveSpeech != null)
                        commentary.KeepPlayback(liveSpeech.Cue);
                    else
                        commentary.MarkPlaybackFailed(speaker != null && speaker.isPlaying);
                }
                else
                {
                    liveScore = (snapshot.HomeGoals, snapshot.AwayGoals);
                    liveSpeed = gameSpeed;
                    speakingTacticalPhase = facts.Scene == LiveScene.Tactics ? commentary.TacticalPhase(snapshot) : null;
                    liveIntroductionEnteredPlay = false;
                    var capture = configuration?.CaptureLiveSpeech == true &&
                        (line.Named ? namedTraceCount < 8 : unnamedTraceCount < 4);
                    var budget = tacticalBudget;
                    var audio = new LiveSpeechAudio(speech, streamVoice, next, line, capture,
                        facts.Scene == LiveScene.Tactics ? characters => ReserveTacticalSpeech(budget, characters) : null);
                    if (preparingTakeover && liveSpeech is { Started: true })
                        pendingLiveSpeech = audio;
                    else
                        liveSpeech = audio;
                    nextPoll = Math.Min(nextPoll, now + 0.05f);
                    if (tacticalCue)
                        Record("战术配音：按本场固定录音锁定的音色发起。");
                    Record($"流式请求：{line.Id}，{next.Source}，{next.Clock}");
                    Record(playbackTimeline.Note(next, now, DateTimeOffset.UtcNow, "请求",
                        preparingTakeover ? "当前句继续，等待后句声音" : "等待声音"));
                }
            }
            else if (tacticalCue || !Play(next, activeRecordings, now, recordRepetition: snapshot.Mode != MatchMode.Replay || !commentary.HasFinished))
                commentary.MarkPlaybackFailed(speaker != null && speaker.isPlaying);
        }
        UpdateTactics(snapshot, now, keepTacticalTiming, decision.Next == null);
        if (commentary.HasFinished && repetitionVoice != null && tacticalBudget?.FixtureKey is { } fixtureKey &&
            repetition.FinishMatch(fixtureKey))
        {
            Record($"终场重复统计：已登记本次比赛，最近 {repetition.CompletedMatches} 场。");
            SaveRepetition(reportFinish: true);
        }
    }

    [HideFromIl2Cpp]
    private LiveLine SelectLiveLine(LiveLineFacts facts, float now)
    {
        if (facts.Scene == LiveScene.Tactics)
        {
            var spoken = new SpokenLine(facts.Detail);
            return recentCommentary.WouldRepeat(spoken, now) ? null :
                new LiveLine("tactics/" + BaseVoiceCache.VoiceKey(facts.Detail), facts.Detail,
                    "像现场解说一样自然、简洁。", default, false, spoken);
        }
        lastLiveLines.TryGetValue(facts.Scene, out var previous);
        return LiveCommentaryLines.Choose(facts, previous, liveLineLibrary.Lines(facts.Scene),
            candidate => !recentCommentary.WouldRepeat(candidate.Speech, now),
            candidate => 2 * repetition.SelectionScore(candidate.Speech) +
                (!string.IsNullOrWhiteSpace(facts.Player) && !candidate.Named ? 1 : 0));
    }

    [HideFromIl2Cpp]
    private void UpdateTactics(MatchSnapshot snapshot, float now, bool keepTiming, bool noSelectedCue)
    {
        var phase = commentary.TacticalPhase(snapshot);
        if (tacticalBudget?.CanRequest != true || ReadTacticalVoice() == null || !keepTiming || phase == null)
        {
            CancelTacticalRequest();
            return;
        }
        var input = (Phase: phase, Home: snapshot.HomeGoals, Away: snapshot.AwayGoals, Observations: tactics.ObservationCount,
            StatisticsRevision: tactics.CurrentStatisticsRevision(snapshot));
        if (tacticalRequest != null && (tacticalInput is not { } previous || previous.Phase != phase ||
            previous.Home != input.Home || previous.Away != input.Away))
            CancelTacticalRequest();
        if (!noSelectedCue || liveSpeech != null || (speaker != null && speaker.isPlaying) ||
            !commentary.CanQueueTactical(now, tacticalRequest == null ? tacticalRequestedAt : float.NegativeInfinity))
            return;
        if (tacticalRequest is { IsCompleted: true } ready)
        {
            CancelTacticalRequest();
            if (ready.IsCompletedSuccessfully && ready.Result is { } line)
                commentary.QueueTactical(line, snapshot, phase, tacticalRequestedAt);
            else if (ready.IsFaulted)
                Record(ready.Exception?.GetBaseException() is TextModelRejection rejected
                    ? $"战术写词失败。{rejected.Message}" : "战术写词失败，继续比赛解说。");
            return;
        }
        if (tacticalRequest == null && (input.Observations > 0 || input.StatisticsRevision > 0) && tacticalInput != input &&
            (tactics.HasNewCurrentStatistics(snapshot, tacticalInput?.StatisticsRevision) || tacticalOpportunity ||
                (phase is "中场" or "加时中场" or "终场") && tacticalInput?.Phase != phase) &&
            configuration.SelectedTextModel is { } writer)
        {
            tacticalOpportunity = false;
            tacticalInput = input;
            tacticalRequestedAt = now;
            tacticalCancellation = new CancellationTokenSource();
            tacticalRequest = tactics.WriteAsync(adaptiveWriter, writer, snapshot, phase, fixtureText, roster, tacticalCancellation.Token);
        }
    }

    [HideFromIl2Cpp]
    private void CancelTacticalRequest()
    {
        if (tacticalRequest is { IsCompleted: false } pending)
            _ = pending.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        else
            _ = tacticalRequest?.Exception;
        tacticalCancellation?.Cancel();
        tacticalCancellation?.Dispose();
        tacticalCancellation = null;
        tacticalRequest = null;
    }

    [HideFromIl2Cpp]
    private void DiscardUnplayedAnalysis()
    {
        tacticalOpportunity |= tacticalRequest != null;
        CancelTacticalRequest();
        commentary.DiscardTacticalAnalysis();
        if (pendingLiveSpeech?.Cue.Scene == CommentaryScene.TacticalAnalysis)
            EndPendingLiveSpeech("战术数据已更新");
        if (liveSpeech is { Started: false } preparing && preparing.Cue.Scene == CommentaryScene.TacticalAnalysis)
            EndLiveSpeech("战术数据已更新");
    }

    [HideFromIl2Cpp]
    private void ObserveTacticalBudget(long fixture, MatchPlaybackController controller, float now)
    {
        var match = (fixture, controller?.Pointer ?? IntPtr.Zero);
        if (budgetMatch == match && (tacticalBudget is { UnavailableReason: null } || now < nextBudgetRead))
            return;
        if (budgetMatch != default && budgetMatch != match)
            ResetTacticalMatch();
        budgetMatch = match;
        tacticalBudget = null;
        nextBudgetRead = now + 1;
        if (fixture <= 0 || configuration == null)
            return;
        var scope = tacticalStatisticsReader.ReadFixtureScope(controller);
        if (scope != null)
        {
            var opened = new MatchStreamingBudget(Path.Combine(Path.GetDirectoryName(configPath), "streaming-budget"),
                scope, fixture, configuration.MatchStreamingBudgetYuan);
            if (presentationFixture != null && presentationFixture != opened.FixtureKey)
            {
                ClearMatchPresentationData();
                commentary.Reset();
                voiceLock.ResetMatch();
                budgetMatch = match;
            }
            presentationFixture = opened.FixtureKey;
            tacticalBudget = opened;
        }
        var status = tacticalBudget == null ? "等待游戏提供本场赛程资料。" : tacticalBudget.UnavailableReason ??
            $"本场流式配音额度：已用 {tacticalBudget.Used} / {tacticalBudget.Limit} 估算计费字符。";
        if (status != budgetStatus)
            Record(status);
        budgetStatus = status;
    }

    [HideFromIl2Cpp]
    private float? ReadNormalHighlightSpeed()
    {
        try
        {
            return matchView.m_matchPreferences is { } preferences
                ? MathF.Round(preferences.LiveMatchSpeedDuringHighlights, 2) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    [HideFromIl2Cpp]
    private bool ReserveTacticalSpeech(MatchStreamingBudget budget, int characters)
    {
        if (budget != null && budget == tacticalBudget && budget.TryReserve(characters))
        {
            Record($"本场流式配音额度：已预留 {characters}，累计 {budget.Used} / {budget.Limit} 估算计费字符。");
            return true;
        }
        Record("本场战术播报停止：剩余额度不足或无法保存用量。");
        return false;
    }

    [HideFromIl2Cpp]
    private bool CanUseLiveSentence(CommentaryCue cue, LiveLine line) =>
        MatchCommentary.IsRequiredPlayback(cue) ||
        repetition.SentenceCount(line.Speech) < configuration.SentencePlaysPerMatch;

    [HideFromIl2Cpp]
    private void RefreshSentenceAliases(RecordingCatalog catalog)
    {
        if (ReferenceEquals(sentenceAliasCatalog, catalog) && sentenceAliasRevision == adaptiveInventoryRevision)
            return;
        catalog.RegisterSentenceKeys(repetition);
        sentenceAliasCatalog = catalog;
        sentenceAliasRevision = adaptiveInventoryRevision;
    }

    [HideFromIl2Cpp]
    private void RegisterLiveDemand(CommentaryCue cue, LiveLine line)
    {
        if (cue.Scene == CommentaryScene.TacticalAnalysis)
            return;
        repetition.RegisterSentence(line.Id, PlaybackRepetition.SentenceKey(line.Speech));
        if (repetition.SentenceCount(line.Speech) >= configuration.SentencePlaysPerMatch &&
            repetition.RegisterUnserved(cue, LiveLineLibrary.Position(cue.LiveLine.Scene),
                liveLineLibrary.Lines(cue.LiveLine.Scene).Select(template =>
                    SpokenLine.TextKey(template.Text.Replace("{球员}", "")))))
            SaveRepetition();
    }

    private void ObserveRepetitionVoice()
    {
        var voice = voiceLock.ActiveVoiceKey ??
            (requestedVoiceSignature == null ? null : BaseVoiceCache.VoiceKey(requestedVoiceSignature));
        if (pendingHistoryVoice == voice && (repetitionVoice == voice || Time.unscaledTime < nextHistoryRead))
            return;
        var changed = pendingHistoryVoice != voice;
        pendingHistoryVoice = voice;
        var ready = repetitionStore.TryRead(voice, out var history);
        if (!ready)
        {
            nextHistoryRead = Time.unscaledTime + 2;
            if (!changed)
                return;
            Record("音色库重复记录暂不可读，稍后重读。");
        }
        repetitionVoice = ready ? voice : null;
        repetitionGeneration++;
        repeatPlanningStop?.Cancel();
        liveDraftStop?.Cancel();
        ResetAdaptiveBatch();
        repetition.Restore(history, preserveCurrent: !changed);
        liveDraftAttempts.Clear();
        liveDraftMissing = Array.Empty<LiveDraftTarget>();
        liveDraftRemaining.Clear();
        liveDraftScan = null;
        repeatBacklog.Replace(null, Array.Empty<RepetitionPlanItem>());
    }

    private void SaveRepetition(bool reportFinish = false)
    {
        if (repetitionVoice is not { } identity)
            return;
        try
        {
            repetitionStore.Write(identity, repetition.Export());
            if (reportFinish)
                Record("终场重复统计：已保存到当前音色库。");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Record("本次未能保存解说统计，播放继续。");
        }
    }

    [HideFromIl2Cpp]
    private bool ReadLineup(float now)
    {
        if (now < nextLineupScan)
            return lineupVisible;
        nextLineupScan = now + 1f;
        var wasVisible = lineupVisible;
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
            if (!lineupVisible)
            {
                if (now >= nextLineupObjectScan)
                {
                    nextLineupObjectScan = now + 5f;
                    lineupObject = Resources.FindObjectsOfTypeAll<GameObject>()
                        .FirstOrDefault(gameObject => gameObject != null && gameObject.activeInHierarchy &&
                            (MatchIntroduction.IsLineupMarker(gameObject.name) ||
                             gameObject.GetComponents<Component>().Any(component => component != null &&
                                 MatchIntroduction.IsLineupMarker(component.GetType().Name))));
                }
                lineupVisible = lineupObject != null && lineupObject.activeInHierarchy;
            }
            if (lineupVisible && !wasVisible)
                Record("已识别赛前阵容画面。");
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
    private long ReadFixtureId(out MatchPlaybackController controller)
    {
        try
        {
            controller = matchView?.m_controller;
            return controller?.Setup?.UniqueIds.matchUniqueId ?? 0;
        }
        catch (Exception)
        {
            controller = null;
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
                repeatPlanningStop?.Cancel();
                ResetAdaptiveBatch();
                repeatBacklog.Replace(null, Array.Empty<RepetitionPlanItem>());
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
            StopPlayback(now);
    }

    [HideFromIl2Cpp]
    private void AdvanceLiveSpeech(float now)
    {
        var audio = liveSpeech;
        if (audio.Started)
        {
            if (audio.Response.IsFaulted || audio.Response.IsCanceled || speaker == null || !speaker.isPlaying)
                EndCurrentLiveSpeech("播中停止");
            else if (audio.HasPlayedAll(speaker.timeSamples))
                EndCurrentLiveSpeech("播完");
            return;
        }

        if (MatchCommentary.HasExpired(audio.Cue, now))
        {
            EndLiveSpeech("待播已过期");
            commentary.MarkPlaybackFailed(speaker != null && speaker.isPlaying);
            return;
        }
        if (audio.Response.IsFaulted || audio.Response.IsCanceled ||
            audio.Response.IsCompletedSuccessfully && !audio.Ready)
        {
            FallbackLiveSpeech(audio, now, "未开播，改播本地");
            return;
        }
        if (!audio.Ready)
            return;
        if (recentCommentary.WouldRepeat(audio.Line.Speech, now))
        {
            EndLiveSpeech("相邻同句已拦截");
            commentary.MarkPlaybackFailed(speaker != null && speaker.isPlaying);
            return;
        }
        if (!CanUseLiveSentence(audio.Cue, audio.Line))
        {
            RegisterLiveDemand(audio.Cue, audio.Line);
            EndLiveSpeech("逐句库存不足，保留补录需求");
            commentary.MarkPlaybackFailed(speaker != null && speaker.isPlaying);
            return;
        }

        audio.SkipLeadingSilence();
        Record(playbackTimeline.Note(audio.Cue, now, DateTimeOffset.UtcNow, "声音就绪", audio.Line.Id));
        StartReadyLiveSpeech(audio, now, replacing: false);
    }

    [HideFromIl2Cpp]
    private void AdvancePendingLiveSpeech(float now)
    {
        var next = pendingLiveSpeech;
        if (next == null)
            return;
        var state = LiveSpeechTransition.Inspect(next, now,
            line => !recentCommentary.WouldRepeat(line.Speech, now), liveSpeech,
            speaker != null ? speaker.timeSamples : 0);
        if (state == LiveSpeechReadiness.Waiting)
            return;
        if (state == LiveSpeechReadiness.Ready && !CanUseLiveSentence(next.Cue, next.Line))
        {
            RegisterLiveDemand(next.Cue, next.Line);
            EndPendingLiveSpeech("逐句库存不足，保留当前句");
            commentary.KeepPlayback(liveSpeech?.Cue);
            return;
        }
        if (state != LiveSpeechReadiness.Ready)
        {
            EndPendingLiveSpeech(state switch
            {
                LiveSpeechReadiness.Expired => "待播已过期，保留当前句",
                LiveSpeechReadiness.Repeated => "相邻同句，保留当前句",
                _ => "后句配音失败，保留当前句"
            });
            commentary.KeepPlayback(liveSpeech?.Cue);
            return;
        }
        Record(playbackTimeline.Note(next.Cue, now, DateTimeOffset.UtcNow, "声音就绪", next.Line.Id));
        next.SkipLeadingSilence();
        StartReadyLiveSpeech(next, now, replacing: true);
    }

    [HideFromIl2Cpp]
    private void StartReadyLiveSpeech(LiveSpeechAudio audio, float now, bool replacing)
    {
        var buffer = Array.Empty<float>();
        AudioClip.PCMReaderCallback read = (Action<Il2CppStructArray<float>>)(output =>
        {
            if (buffer.Length != output.Length)
                buffer = new float[output.Length];
            audio.Read(buffer);
            for (var i = 0; i < buffer.Length; i++)
                output[i] = buffer[i];
        });
        var clip = AudioClip.Create(audio.Line.Id, LiveSpeechAudio.PlaybackCapacity, 1, DoubaoSpeechClient.SampleRate, true, read);
        if (clip == null)
        {
            if (replacing)
            {
                EndPendingLiveSpeech("游戏未能创建后句声音，保留当前句");
                commentary.KeepPlayback(liveSpeech?.Cue);
            }
            else
                FallbackLiveSpeech(audio, now, "游戏未能创建流式声音");
            return;
        }
        if (replacing)
        {
            pendingLiveSpeech = null;
            EndCurrentLiveSpeech("更新的精彩事件接管，后句已就绪");
            liveSpeech = audio;
        }
        livePcmReader = read;
        audio.Started = StartPlayback(clip, now);
        if (!audio.Started)
        {
            FallbackLiveSpeech(audio, now, "游戏未能开播");
            return;
        }
        if (audio.Cue.Scene == CommentaryScene.TacticalAnalysis)
            tactics.MarkSpoken(audio.Line.Text);
        else
            lastLiveLines[audio.Cue.LiveLine.Scene] = audio.Line.Id;
        RegisterLiveDemand(audio.Cue, audio.Line);
        repetition.Played(LiveLineLibrary.Position(audio.Cue.LiveLine.Scene), audio.Line.Id, audio.Line.Speech);
        CommitStartedPlayback(audio.Cue, audio.Line.Speech, now, audio.Line.Named, repetition.HasCountedCurrent);
        Record(FormattableString.Invariant($"流式开播：{audio.Line.Id}，{audio.Cue.Clock}，入队后 {now - audio.Cue.QueuedAt:F3} 秒，首段有声 {audio.FirstSoundMs:F0} 毫秒，点名 {audio.Line.Named}"));
    }

    [HideFromIl2Cpp]
    private void EndPendingLiveSpeech(string reason)
    {
        var audio = pendingLiveSpeech;
        if (audio == null)
            return;
        pendingLiveSpeech = null;
        SaveLiveSpeechTrace(audio, 0, reason, audio.Response.Status);
        Record($"流式结束：{audio.Line.Id}，{audio.Cue.Clock}，{reason}，已开播 False，播放 0.00 秒，收到 {audio.PlaybackCounts(0).ReceivedSamples} 个采样，句中补静音 0 段共 0 毫秒，最长 0 毫秒，服务响应 {audio.Response.Status}");
        Record(playbackTimeline.Note(audio.Cue, Time.unscaledTime, DateTimeOffset.UtcNow, "取消", reason));
        audio.Dispose();
    }

    [HideFromIl2Cpp]
    private void FallbackLiveSpeech(LiveSpeechAudio audio, float now, string reason)
    {
        EndLiveSpeech(reason);
        if (audio.Cue.Scene == CommentaryScene.TacticalAnalysis)
        {
            commentary.MarkPlaybackFailed(speaker != null && speaker.isPlaying);
            return;
        }
        var recordings = voiceLock.ForCue(audio.Cue, requestedVoiceSignature);
        if (!recordings.HasRecording(audio.Cue))
        {
            commentary.ReportMissing(audio.Cue);
            commentary.MarkPlaybackFailed(speaker != null && speaker.isPlaying);
        }
        else if (!Play(audio.Cue, recordings, now, recordRepetition: true))
            commentary.MarkPlaybackFailed(speaker != null && speaker.isPlaying);
    }

    [HideFromIl2Cpp]
    private void EndLiveSpeech(string reason)
    {
        EndPendingLiveSpeech(reason);
        EndCurrentLiveSpeech(reason);
    }

    [HideFromIl2Cpp]
    private void EndCurrentLiveSpeech(string reason)
    {
        if (liveSpeech == null)
            return;
        var audio = liveSpeech;
        liveSpeech = null;
        var playerPosition = audio.Started && speaker != null ? speaker.timeSamples : 0;
        if (audio.Started)
            reason = audio.EndReason(playerPosition, reason);
        const double sampleRate = DoubaoSpeechClient.SampleRate;
        var counts = audio.PlaybackCounts(playerPosition);
        var responseStatus = audio.Response.Status;
        SaveLiveSpeechTrace(audio, playerPosition, reason, responseStatus);
        var response = responseStatus switch
        {
            TaskStatus.RanToCompletion => "已收完",
            TaskStatus.Faulted => "失败",
            TaskStatus.Canceled => "取消",
            _ => "仍在接收",
        };
        if (audio.Started && speaker != null)
            StopPlayback(Time.unscaledTime, reason);
        audio.Dispose();
        livePcmReader = null;
        var firstGap = counts.FirstGap is int first
            ? FormattableString.Invariant($"，首处在 {first / sampleRate:F3} 秒") : "";
        var tailLabel = responseStatus == TaskStatus.RanToCompletion ? "末段填静音" : "结束前未确认的静音";
        Record(FormattableString.Invariant(
            $"流式结束：{audio.Line.Id}，{audio.Cue.Clock}，{reason}，已开播 {audio.Started}，播放 {playerPosition / sampleRate:F2} 秒，收到 {counts.ReceivedSamples} 个采样，句中补静音 {counts.GapCount} 段共 {counts.GapSamples * 1000 / sampleRate:F0} 毫秒，最长 {counts.LongestGap * 1000 / sampleRate:F0} 毫秒{firstGap}，{tailLabel} {counts.TailSamples * 1000 / sampleRate:F0} 毫秒，服务响应 {response}"));
        if (!audio.Started)
            Record(playbackTimeline.Note(audio.Cue, Time.unscaledTime, DateTimeOffset.UtcNow, "取消", reason));
    }

    [HideFromIl2Cpp]
    private void SaveLiveSpeechTrace(LiveSpeechAudio audio, int playerPosition, string reason, TaskStatus responseStatus)
    {
        var trace = audio.Capture(playerPosition);
        if (trace == null)
            return;
        var slot = audio.Line.Named ? $"named-{++namedTraceCount}" : $"unnamed-{++unnamedTraceCount}";
        var path = Path.Combine(Path.GetDirectoryName(configPath), "stream-traces", slot);
        _ = Task.Run(() =>
        {
            try
            {
                trace.Write(path, audio.Line, audio.Cue.Clock, reason, responseStatus);
                modelLog.Enqueue($"已保存流式对照：{slot}，{audio.Line.Id}，{audio.Cue.Clock}");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                modelLog.Enqueue($"流式对照保存失败：{slot}，{error.GetType().Name}");
            }
        });
    }

    private void Fade(float now)
    {
        fadeStarted = now;
        Record("离开当前播放时机，开始淡出。");
        if (playbackTimeline.Current != null)
            Record(playbackTimeline.Note(playbackTimeline.Current, now, DateTimeOffset.UtcNow, "淡出", ""));
    }

    [HideFromIl2Cpp]
    private void UpdateLiveDrafts()
    {
        if (liveDraft != null)
        {
            if (!liveDraft.IsCompleted)
                return;
            var finished = liveDraft;
            liveDraft = null;
            liveDraftStop.Dispose();
            liveDraftStop = null;
            var currentRequest = liveDraftRequest.Configuration == liveDraftConfiguration &&
                liveDraftRequest.Voice == repetitionGeneration;
            if (finished.IsFaulted)
            {
                var failure = finished.Exception.GetBaseException();
                Record($"流式文稿补写失败：{failure.GetType().Name}");
                if (currentRequest && !retryingLiveDraft &&
                    (failure is InvalidDataException or System.Text.Json.JsonException ||
                     failure is HttpRequestException http && (http.StatusCode == null || (int)http.StatusCode >= 500)))
                    liveDraftMissing = liveDraftTargets;
                else if (currentRequest)
                    liveDraftRemaining.Clear();
            }
            else if (finished.IsCompletedSuccessfully && currentRequest)
                PublishLiveDrafts(finished.Result);
        }
        var writer = configuration?.SelectedTextModel;
        if (!voiceGenerationEnabled || string.IsNullOrWhiteSpace(writer?.Endpoint) ||
            adaptiveBatch != null || adaptiveJob != null || starterWriting != null ||
            starterDrafts != null && (!StarterProfileReady || !ReferenceEquals(liveLineLibrary, starterDrafts.Live)))
            return;
        if (liveDraftMissing.Length > 0)
        {
            var missing = liveDraftMissing;
            liveDraftMissing = Array.Empty<LiveDraftTarget>();
            StartLiveDrafts(writer, missing.Where(CanStillRotate).ToArray(), retry: true);
            return;
        }
        if (liveDraftRemaining.Count > 0)
        {
            StartNextLiveBatch(writer);
            return;
        }
        if (liveDraftScan == (repetition.Revision, liveDraftConfiguration))
            return;
        var rotations = repetition.SentenceRotations(configuration.CrossMatchRepeatRatio);
        foreach (var scene in StarterDrafts.LiveScenes)
        {
            if (liveDraftAttempts.TryGetValue(scene, out var attempted) && attempted == repetition.Revision)
                continue;
            var position = LiveLineLibrary.Position(scene);
            var lines = liveLineLibrary.Lines(scene);
            foreach (var line in lines)
                repetition.RegisterSentence(line.Id, SpokenLine.TextKey(line.Text.Replace("{球员}", "")));
            var count = repetition.CurrentAdditionsNeeded(position,
                lines.Select(line => SpokenLine.TextKey(line.Text.Replace("{球员}", ""))), configuration.SentencePlaysPerMatch);
            var rotationKey = position + "/" + BaseVoiceCache.VoiceKey(requestedVoiceSignature);
            var retire = repetition.CanRotate(rotationKey, configuration.CrossMatchRotationGap)
                ? rotations.FirstOrDefault(candidate => candidate.Position == position &&
                    lines.Any(line => line.Id == candidate.RepeatedStatement)).RepeatedStatement
                : null;
            if (count == 0 && retire == null)
                continue;
            liveDraftRemaining.Add(new LiveDraftTarget(scene, count == 0 ? retire : null, rotationKey, Math.Max(1, count)));
        }
        liveDraftScan = (repetition.Revision, liveDraftConfiguration);
        StartNextLiveBatch(writer);
    }

    [HideFromIl2Cpp]
    private void StartNextLiveBatch(ModelChoice writer)
    {
        var batch = new List<LiveDraftTarget>();
        var space = AdaptiveLineWriter.BackgroundLinesPerRequest;
        while (space > 0 && liveDraftRemaining.Count > 0)
        {
            var target = liveDraftRemaining[0];
            if (!CanStillRotate(target))
            {
                liveDraftRemaining.RemoveAt(0);
                continue;
            }
            var count = Math.Min(space, target.Count);
            batch.Add(target with { Count = count });
            space -= count;
            if (count == target.Count)
                liveDraftRemaining.RemoveAt(0);
            else
                liveDraftRemaining[0] = target with { Count = target.Count - count };
        }
        StartLiveDrafts(writer, batch.ToArray(), retry: false);
    }

    [HideFromIl2Cpp]
    private void StartLiveDrafts(ModelChoice writer, LiveDraftTarget[] targets, bool retry)
    {
        if (targets.Length == 0)
            return;
        liveDraftTargets = targets;
        retryingLiveDraft = retry;
        liveDraftRequest = (liveDraftConfiguration, repetitionGeneration, repetition.Revision);
        foreach (var target in targets)
            liveDraftAttempts[target.Scene] = repetition.Revision;
        var tasks = targets.Select(target => AdaptiveWritingTask.ForLive(target.Scene, target.Count,
            liveLineLibrary.Lines(target.Scene))).ToArray();
        liveDraftStop = CancellationTokenSource.CreateLinkedTokenSource(adaptiveStop.Token);
        var count = tasks.Sum(task => task.Count);
        var style = configuration.CommentaryStyle;
        liveDraft = TraceWriting($"流式文稿批量写词（{count} 条）",
            () => AdaptiveLineWriter.WriteAsync(adaptiveWriter, writer, tasks, liveDraftStop.Token, style: style));
        Record($"流式文稿补写安排：{tasks.Length} 个场景，{count} 条。");
    }

    [HideFromIl2Cpp]
    private void PublishLiveDrafts(BaseVoiceLine[][] drafts)
    {
        var missing = new List<LiveDraftTarget>();
        foreach (var (target, lines) in liveDraftTargets.Zip(drafts))
        {
            if (liveDraftRequest.Revision != repetition.Revision && !CanStillRotate(target))
            {
                Record($"流式文稿换新条件已改变，保留旧句：{target.Scene}。");
                continue;
            }
            try
            {
                var added = liveLineLibrary.Apply(target.Scene, lines.Select(line => LiveLineLibrary.Draft(target.Scene, line)),
                    target.Retire);
                if (added > 0)
                {
                    repetition.CurrentAdditionsNeeded(LiveLineLibrary.Position(target.Scene),
                        liveLineLibrary.Lines(target.Scene).Select(template =>
                            SpokenLine.TextKey(template.Text.Replace("{球员}", ""))), configuration.SentencePlaysPerMatch);
                    SaveRepetition();
                }
                if (added > 0 && target.Retire != null)
                {
                    repetition.MarkRotated(target.RotationKey);
                    SaveRepetition();
                }
                if (!retryingLiveDraft && added < target.Count)
                    missing.Add(target with { Count = target.Count - added });
                else if (added < target.Count)
                {
                    liveDraftRemaining.RemoveAll(item => item.Scene == target.Scene);
                    Record($"流式文稿仍缺 {target.Count - added} 条，等新统计再评估：{target.Scene}。");
                }
                Record($"流式文稿已入库：{target.Scene}，{added}/{target.Count} 条。");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                liveDraftRemaining.RemoveAll(item => item.Scene == target.Scene);
                Record($"流式文稿保存失败：{target.Scene}，继续使用原句。");
            }
        }
        liveDraftMissing = missing.ToArray();
    }

    [HideFromIl2Cpp]
    private bool CanStillRotate(LiveDraftTarget target) => target.Retire == null ||
        repetition.CanRotate(target.RotationKey, configuration.CrossMatchRotationGap) &&
        repetition.SentenceRotations(configuration.CrossMatchRepeatRatio)
            .Any(item => item.Position == LiveLineLibrary.Position(target.Scene) && item.RepeatedStatement == target.Retire);
    [HideFromIl2Cpp]
    private bool Play(CommentaryCue cue, RecordingCatalog activeRecordings, float now, bool recordRepetition)
    {
        RefreshSentenceAliases(activeRecordings);
        activeRecordings.MatchSentenceCount = speech => repetition.SentenceCount(speech);
        activeRecordings.MatchSentenceExposure = speech => repetition.SentenceExposure(speech);
        activeRecordings.MatchSentenceLimit = MatchCommentary.IsRequiredPlayback(cue)
            ? int.MaxValue : configuration.SentencePlaysPerMatch;
        var selection = recentCommentary.Reserve(activeRecordings, cue, commentary.CanPlaySharedBodyName(cue, now),
            now, out var rejected);
        if (rejected != null)
        {
            var gap = recentCommentary.EndedAt is double ended
                ? FormattableString.Invariant($"间隔 {now - ended:F3} 秒")
                : "同句仍在播";
            var action = selection == null ? "跳过，无替代" : "改播 " + selection.Clip.Name;
            Record(FormattableString.Invariant(
                $"相邻同句已拦截：{DateTimeOffset.UtcNow:O}，{cue.Scene}，{cue.AudioPosition ?? RecordingCatalog.DefaultPosition(cue.Scene)}，{cue.Source}，{cue.Clock}，{rejected.Name}，{gap}，{action}"));
        }
        if (selection == null)
        {
            var position = activeRecordings.PositionFor(cue);
            var sentences = activeRecordings.SentenceKeys(position).ToArray();
            if (rejected == null && sentences.Length > 0 &&
                sentences.All(sentence => repetition.SentenceCount(sentence) >= configuration.SentencePlaysPerMatch))
            {
                if (repetition.RegisterUnserved(cue, position, sentences))
                    SaveRepetition();
                Record($"逐句库存不足：{position}，本场每句已播 {configuration.SentencePlaysPerMatch} 遍，登记补录。");
            }
            return false;
        }
        var recording = selection.Clip;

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

        Record($"录音已挂到播放器：{name}，{cue.Source}，{cue.Clock}");
        if (liveSpeech?.Cue.Scene == CommentaryScene.TacticalAnalysis)
            EndLiveSpeech("更新的精彩事件接管");
        if (StartPlayback(clip, now))
        {
            playingSelection = selection;
            activeRecordings.MarkPlayed(selection);
            if (recordRepetition && repetition.SentenceCount(selection.Speech) >= configuration.SentencePlaysPerMatch &&
                selection.History.Count(part => !part.Position.StartsWith("names/", StringComparison.Ordinal) &&
                    !part.Position.StartsWith("named-fragments/", StringComparison.Ordinal)) == 1)
            {
                var position = activeRecordings.PositionFor(cue);
                if (repetition.RegisterUnserved(cue, position, activeRecordings.SentenceKeys(position)))
                    SaveRepetition();
            }
            foreach (var part in selection.History)
                BaseVoiceCache.MarkNamePlayed(part.NamePath);
            CommitStartedPlayback(cue, selection.Speech, now, selection.History.Any(part =>
                part.Position.StartsWith("names/player/", StringComparison.Ordinal)),
                recordRepetition && repetition.Played(selection, cue.Scene));
            Record($"已开播：{name}，{cue.Scene}，{cue.Source}，{cue.Clock}");
            return true;
        }
        Record($"录音未能开播：{name}");
        return false;
    }

    [HideFromIl2Cpp]
    private bool StartPlayback(AudioClip clip, float now)
    {
        if (speaker == null)
        {
            speaker = gameObject.AddComponent<AudioSource>();
            if (speaker == null)
            {
                Destroy(clip);
                return false;
            }
            speaker.playOnAwake = false;
            speaker.spatialBlend = 0f;
        }
        if (playingClip != null && speaker.isPlaying)
            Record($"打断：{playingClip.name}，改播 {clip.name}");
        StopPlayback(now);
        playingClip = clip;
        speaker.clip = clip;
        speaker.volume = 1f;
        speaker.Play();
        if (speaker.isPlaying)
            return true;
        StopPlayback(now);
        return false;
    }

    [HideFromIl2Cpp]
    private void StopPlayback(float now, string outcome = "中断")
    {
        var ended = playbackTimeline.End(now, DateTimeOffset.UtcNow, outcome);
        if (ended != null)
            Record(ended);
        if (speaker != null && playingClip != null)
        {
            speaker.Stop();
            recentCommentary.MarkEnded(now);
            speaker.clip = null;
        }
        if (playingClip != null)
            Destroy(playingClip);
        playingClip = null;
        playingSelection = null;
        fadeStarted = -1f;
    }

    [HideFromIl2Cpp]
    private void CommitStartedPlayback(CommentaryCue cue, SpokenLine speech, float now, bool named, bool statisticsChanged)
    {
        Record(playbackTimeline.Begin(cue, now, DateTimeOffset.UtcNow, MatchCommentary.RoutinePlaybackGroup(cue)));
        recentCommentary.MarkStarted(speech);
        commentary.MarkPlaybackStarted(cue, now, named);
        if (statisticsChanged)
            SaveRepetition();
    }

    [HideFromIl2Cpp]
    private void PrepareMatchNames(float now)
    {
        if (requestedVoiceLibrary == null || string.IsNullOrEmpty(requestedVoiceSignature))
            return;
        try
        {
            var setup = matchView?.m_controller?.Setup;
            if (setup == null)
                return;
            if (now >= nextRosterScan && setup.Entities is { } entities)
            {
                nextRosterScan = now + 1f;
                var players = new List<MatchPlayer>();
                for (var i = 0; i < entities.Length; i++)
                {
                    var entity = entities[i];
                    if (entity.kind != SI.Match.EntityKind.Player || entity.uniqueID <= 0 || entity.teamIndex is not (0 or 1))
                        continue;
                    var name = MatchPlayer.ReadSpokenName(entity.billboardName, entity.shirtName);
                    if (!string.IsNullOrWhiteSpace(name))
                        players.Add(new MatchPlayer(entity.uniqueID, entity.teamIndex == 0 ? "Home" : "Away", name));
                }
                var additions = players.Except(roster).ToArray();
                if (additions.Length > 0)
                    roster = MatchPlayer.UpdateRoster(roster, additions);
            }
            if (string.IsNullOrWhiteSpace(fixtureText?.Competition) && now >= nextFixtureNameScan)
            {
                nextFixtureNameScan = now + 1f;
                if (ReadFixtureNames() is { } names)
                    fixtureText = names;
            }
        }
        catch (Exception)
        {
            // Game screens and match resources may not finish loading together.
        }
    }

    [HideFromIl2Cpp]
    private static FixtureDisplayNames? ReadFixtureNames()
    {
        FixtureDisplayNames? found = null;
        foreach (var document in Resources.FindObjectsOfTypeAll<UIDocument>())
        {
            if (document == null || !document.gameObject.activeInHierarchy || document.rootVisualElement is not { } root)
                continue;
            if (!ReadMatchNamePanels(root, ref found))
                return null;
        }
        return found;
    }

    [HideFromIl2Cpp]
    private static bool ReadMatchNamePanels(VisualElement element, ref FixtureDisplayNames? found)
    {
        if (!element.visible || element.resolvedStyle.display == DisplayStyle.None)
            return true;
        if (MatchIntroduction.IsTeamNewsMarker(element.name) || MatchIntroduction.IsTeamNewsMarker(element.GetType().Name) ||
            MatchIntroduction.IsLineupMarker(element.name) || MatchIntroduction.IsLineupMarker(element.GetType().Name))
        {
            var home = FindMatchText(element, "HomeTeamName");
            var away = FindMatchText(element, "AwayTeamName");
            if (home != null && away != null)
            {
                var names = new FixtureDisplayNames(home, away, FindMatchText(element, "CompetitionName"));
                if (!FixtureDisplayNames.TryMerge(ref found, names))
                    return false;
            }
        }
        for (var i = 0; i < element.childCount; i++)
            if (!ReadMatchNamePanels(element.ElementAt(i), ref found))
                return false;
        return true;
    }

    [HideFromIl2Cpp]
    private static string FindMatchText(VisualElement node, string name)
    {
        if (!node.visible || node.resolvedStyle.display == DisplayStyle.None)
            return null;
        if (node.name == name && node.TryCast<TextElement>() is { } text &&
            FixtureDisplayNames.ReadName(text.text) is { } plainName)
            return plainName;
        for (var i = 0; i < node.childCount; i++)
            if (FindMatchText(node.ElementAt(i), name) is { } found)
                return found;
        return null;
    }

    [HideFromIl2Cpp]
    private string ReadPlayerName(MatchFrame frame, int index, MatchCommentaryEvent matchEvent,
        string code, string team, bool goal, string display)
    {
        var use = NameVoiceLibrary.PlayerUseForEvent(code, goal);
        if (!use.HasValue)
            return default;
        var scorer = use == PlayerNameUse.Goal;
        if (roster.Length == 0 || team is not ("Home" or "Away"))
        {
            if (scorer)
                ReportScorer(index, matchEvent.TimeSlice, code, roster.Length == 0 ? "名单未就绪" : "进球事件未给出球队");
            return default;
        }
        try
        {
            var ids = matchEvent.PlayerUniqueIDs;
            if (ids == null)
            {
                if (scorer)
                    ReportScorer(index, matchEvent.TimeSlice, code, "进球事件未给出球员");
                return default;
            }
            MatchPlayer? resolved;
            if (scorer)
            {
                var slots = ids.ToArray();
                var primary = MatchPlayer.ResolvePrimaryScorer(team, slots, roster);
                resolved = primary;
                if (resolved == null && slots.Length > 0 && slots[0] > 0)
                    resolved = ReadConfirmedScorer(frame, index, matchEvent.TimeSlice, team,
                        slots.Where(id => id > 0).Distinct().ToArray());
                ReportScorer(index, matchEvent.TimeSlice, code, primary.HasValue ? "事件确认" :
                    resolved.HasValue ? "与上一脚射门一致" : "没有足够信息确认");
            }
            else if (MatchSignal.IsLiveSave(code))
            {
                // Accept a single event participant only when the game's own save commentary names that player.
                resolved = MatchPlayer.Resolve(team, ids, roster, requireSingleParticipant: true);
                if (resolved is { } keeper && !display.Replace("\u200b", "").Contains(keeper.Name, StringComparison.OrdinalIgnoreCase))
                    resolved = null;
            }
            else
                resolved = MatchPlayer.Resolve(team, ids, roster,
                    requireSingleParticipant: code is NameVoiceLibrary.InterceptionEvent or "EventPerfectSlideTackle");
            return resolved?.Name;
        }
        catch (Exception)
        {
            return default;
        }
    }

    [HideFromIl2Cpp]
    private void ReportScorer(int index, int clock, string code, string status)
    {
        var key = (index, clock);
        if (reportedScorers.TryGetValue(key, out var previous) && previous == status)
            return;
        reportedScorers[key] = status;
        Record($"进球点名身份：{code}，{clock}，{status}");
    }

    [HideFromIl2Cpp]
    private MatchPlayer? ReadConfirmedScorer(MatchFrame frame, int goalIndex, int goalClock, string team, int[] goalPlayers)
    {
        if (goalPlayers.Length != 2)
            return null;
        var events = frame.CommentaryEvents;
        MatchPlayer? shooter = null;
        long elapsed = -1;
        for (var index = goalIndex - 1; index >= 0; index--)
        {
            var shot = events[index];
            if (shot == null)
                continue;
            var gap = (long)goalClock - shot.TimeSlice;
            if (gap > 8)
                break;
            var eventId = shot.CommentaryEventID;
            if (gap < 0 || eventId.IsAnyTypeOfGoal())
                return null;
            var code = eventId.ToString();
            if (NameVoiceLibrary.PlayerUseForEvent(code, goal: false) != PlayerNameUse.Attack)
            {
                // An intervening shot or save can change who actually scored.
                if (NameVoiceLibrary.CanBreakScoringAttribution(code) ||
                    eventId.TakePenalty() || eventId.ShotFreeKick())
                    return null;
                continue;
            }
            if (shooter != null || shot.Team.ToString() != team || shot.PlayerUniqueIDs is not { } ids ||
                MatchPlayer.Resolve(team, ids, roster) is not { } player)
                return null;
            shooter = player;
            elapsed = gap;
        }
        return MatchPlayer.ConfirmScorer(team, goalPlayers, roster, shooter, elapsed);
    }

    [HideFromIl2Cpp]
    private Task VerifyRecordingText(byte[] audio, BaseVoiceLine line, CancellationToken token)
    {
        var endpoint = configuration?.VoiceTranscriptEndpoint;
        return string.IsNullOrEmpty(endpoint) ? Task.CompletedTask : transcriptClient.VerifyAsync(endpoint, audio, line, token);
    }

    [HideFromIl2Cpp]
    private Task CheckTranscriptReady(CancellationToken token)
    {
        var endpoint = configuration?.VoiceTranscriptEndpoint;
        return string.IsNullOrEmpty(endpoint) ? Task.CompletedTask : transcriptClient.CheckReadyAsync(endpoint, token);
    }

    [HideFromIl2Cpp]
    private async Task<byte[]> SynthesizeChecked(ModelChoice profile, BaseVoiceLine line, CancellationToken token, SpeechPurpose purpose)
    {
        await CheckTranscriptReady(token).ConfigureAwait(false);
        return await speech.SynthesizeAsync(profile, line, token, purpose).ConfigureAwait(false);
    }

    [HideFromIl2Cpp]
    private void RegisterMissingRecording(CommentaryCue cue, bool fallback)
    {
        var voice = voiceLock.ActiveVoiceKey ??
            (requestedVoiceSignature == null ? null : BaseVoiceCache.VoiceKey(requestedVoiceSignature));
        if (missingAudio.Record(voice, cue, fallback))
        {
            var position = MissingAudio.Position(cue);
            var reason = fallback ? "本次可用通用录音" : "本次缺少适用录音";
            Record($"已登记待补录：{cue.Scene}，{position}，{reason}");
        }
    }

    [HideFromIl2Cpp]
    private void PublishToMatch(BaseVoiceLine line, Recording recording)
    {
        if (requestedVoiceSignature != null)
            missingAudio.Complete(BaseVoiceCache.VoiceKey(requestedVoiceSignature),
                line.Position ?? RecordingCatalog.DefaultPosition(line.Scene));
        voiceLock.PublishRecording(requestedVoiceSignature, line, recording);
    }

    [HideFromIl2Cpp]
    private void UpdateAdaptiveVoice(float now)
    {
        FinishAdaptiveBatch(now);
        if (adaptiveJob != null)
        {
            if (!adaptiveJob.IsCompleted)
                return;
            Exception failure = adaptiveJob.Exception?.GetBaseException();
            PreparedAdaptiveAudio finishedAudio = null;
            var canceled = adaptiveJobStop?.IsCancellationRequested == true;
            if (!canceled && adaptiveJob.IsCompletedSuccessfully)
            {
                var (completedAudio, completedDraft, serviceFailure) = adaptiveJob.Result;
                finishedAudio = completedAudio;
                failure = serviceFailure;
                if (adaptiveConfigurationGeneration == configurationGeneration)
                {
                    adaptiveDraft = completedDraft;
                    adaptivePrepared = completedAudio;
                }
                try
                {
                    if (completedAudio != null && !TryPublishAdaptive(completedAudio))
                        return;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                    VoiceServiceException or InvalidDataException)
                {
                    failure = error;
                }
            }
            adaptiveJob = null;
            adaptiveJobStop?.Dispose();
            adaptiveJobStop = null;
            if (canceled)
                failure = null;
            if (failure is VoiceServiceException { Failure: VoiceServiceFailure.InvalidAudio } rejected &&
                adaptiveConfigurationGeneration == configurationGeneration)
            {
                adaptiveAudioRejected.Add(adaptiveRequest.Position);
                adaptiveRetry.Reset();
                adaptiveDraft = null;
                adaptivePrepared = null;
                Record($"补录未通过录音检查，本次运行跳过：{adaptiveRequest.Position}，{rejected.Message}");
                return;
            }
            if (failure is VoiceServiceException { Failure: VoiceServiceFailure.Capacity } &&
                adaptiveCapacity.Defer(adaptiveJobProfile, adaptiveRequest.Position, adaptiveRetired, finishedAudio))
            {
                if (finishedAudio == null && adaptiveIsRepeat && adaptiveDraft is { } waitingDraft &&
                    adaptiveStatisticsGeneration == repetitionGeneration)
                    adaptiveBatchDrafts.Add(new AdaptiveBatchTarget(adaptiveRequest.Scene, adaptiveRequest.Position,
                        adaptiveIsRotation, adaptiveRetired, adaptiveSupersededStarter), new[] { waitingDraft });
                adaptiveRetry.Reset();
                adaptiveDraft = null;
                adaptivePrepared = null;
                if (adaptiveVoiceMessage != AdaptiveCapacityMessage)
                    Record(AdaptiveCapacityMessage);
                adaptiveVoiceMessage = AdaptiveCapacityMessage;
                return;
            }
            if (failure != null && adaptiveConfigurationGeneration == configurationGeneration)
            {
                var pauseReason = AdaptiveRetry.PauseReason(failure);
                if (adaptiveRetry.Failed(now) && pauseReason == null)
                    pauseReason = "补录多次失败，请检查服务后重新选择模型或重启游戏。";
                adaptivePaused = pauseReason != null;
                var message = adaptivePaused ? $"已暂停通用补录。{pauseReason}已有录音继续使用。" :
                    "通用补录暂未完成，原有录音继续使用。";
                if (adaptiveVoiceMessage != message)
                    Record(message);
                adaptiveVoiceMessage = message;
            }
        }
        var textProfile = configuration?.SelectedTextModel;
        if (adaptivePaused || !voiceGenerationEnabled || configuration?.Enabled != true || readingVoice != null ||
            string.IsNullOrWhiteSpace(textProfile?.Model) || string.IsNullOrWhiteSpace(textProfile.Endpoint) ||
            !adaptiveRetry.MayAttempt(now) || requestedVoiceSignature == null)
            return;
        var signature = requestedVoiceSignature;
        var key = BaseVoiceCache.VoiceKey(signature);
        if (voiceLock.ActiveVoiceKey is { } activeKey && activeKey != key)
            return;
        if (!adaptiveRetry.HasFailures)
        {
            var missing = missingAudio.Next(key, position => !adaptiveAudioRejected.Contains(position) &&
                adaptiveCapacity.Allows(position, null) &&
                (starterDrafts?.IsStarterPosition(position) != true || starterAudioReady.Contains(position)));
            if (!missing.HasValue && starterDrafts != null && !StarterProfileReady)
                return;
            if (!missing.HasValue && !UpdateRepeatPlan(key))
                return;
            RepetitionPlanItem? repeating = null;
            if (!missing.HasValue)
            {
                bool CanPrepare(RepetitionPlanItem item) => !adaptiveAudioRejected.Contains(item.Position) &&
                    adaptiveCapacity.Allows(item.Position, item.Retired);
                repeating = repeatBacklog.Next(key, item => CanPrepare(item) &&
                    (adaptiveBatchDrafts.Has(AdaptiveBatchTarget.From(item)) ||
                        adaptiveCapacity.Waiting(item.Position, item.Retired) != null));
                if (!repeating.HasValue)
                {
                    if (adaptiveBatch != null || liveDraft != null)
                        return;
                    var plan = adaptiveBatchDrafts.Plan(repeatBacklog.Pending(key).Where(CanPrepare));
                    if (plan.Sum(item => item.Count) > 1)
                    {
                        if (adaptiveBatchRetry.MayAttempt(now))
                            StartAdaptiveBatch(plan, signature, textProfile);
                        return;
                    }
                    repeating = repeatBacklog.Next(key, CanPrepare);
                }
            }
            if (!missing.HasValue && !repeating.HasValue)
                return;
            adaptiveRequest = missing ?? new MissingRecording(key, repeating.Value.Scene, repeating.Value.Position, 0);
            adaptiveIsRepeat = repeating.HasValue;
            adaptiveIsRotation = repeating?.Rotation == true;
            adaptiveRetired = repeating?.Retired;
            adaptiveSupersededStarter = repeating?.SupersededStarter;
            adaptiveStatisticsGeneration = repetitionGeneration;
        }
        var request = adaptiveRequest;
        var retired = adaptiveRetired;
        var voiceProfile = requestedVoiceChoice;
        var style = configuration.CommentaryStyle;
        adaptiveConfigurationGeneration = configurationGeneration;
        adaptiveVoiceSignature = signature;
        adaptiveJobProfile = (signature, textProfile.Endpoint, textProfile.Model);
        adaptiveJobStop = CancellationTokenSource.CreateLinkedTokenSource(adaptiveStop.Token);
        var cancellation = adaptiveJobStop.Token;
        var starterTexts = AdaptiveStarterTexts(request.Position);
        var draftKey = (signature, request.Position, retired, configurationGeneration);
        var draft = draftKey == adaptiveDraftKey ? adaptiveDraft : null;
        var prepared = draftKey == adaptiveDraftKey ? adaptivePrepared : null;
        prepared ??= adaptiveCapacity.Waiting(request.Position, retired);
        var batchDraft = draft == null && prepared == null && adaptiveIsRepeat
            ? adaptiveBatchDrafts.Take(new AdaptiveBatchTarget(request.Scene, request.Position,
                adaptiveIsRotation, retired, adaptiveSupersededStarter)) : null;
        var writingLabel = adaptiveIsRepeat ? "补足批量尾项的单条写词" : "急用单条写词";
        adaptiveDraftKey = draftKey;
        adaptiveJob = Task.Run(async () =>
        {
            try
            {
                if (prepared == null)
                {
                    await CheckTranscriptReady(cancellation).ConfigureAwait(false);
                    if (batchDraft is { } candidate)
                    {
                        draft = candidate;
                        baseVoiceCache.EnsureAdaptiveCapacity(signature, request.Position, retired);
                        var known = AdaptiveRecordingRun.ReadKnownStatements(baseVoiceCache, signature,
                            request.Position, starterTexts, cancellation);
                        if (known.Any(text => AdaptiveRecordingRun.Normalize(text) == AdaptiveRecordingRun.Normalize(candidate.Text)))
                            return (null, null, (Exception)null);
                    }
                    else if (draft == null)
                        draft = await AdaptiveRecordingRun.WriteAsync(baseVoiceCache, signature, request,
                            (item, known, token) => TraceWriting($"{writingLabel}（{item.Position}）", () =>
                                AdaptiveLineWriter.WriteAsync(adaptiveWriter, textProfile, item.Scene, item.Position, token, known, style)),
                            cancellation, starterTexts, retired).ConfigureAwait(false);
                    else
                        baseVoiceCache.EnsureAdaptiveCapacity(signature, request.Position, retired);
                    prepared = await baseVoiceCache.PrepareAdaptiveAudio(draft.Value,
                        (line, token) => SynthesizeChecked(voiceProfile, line, token, SpeechPurpose.Adaptive),
                        cancellation).ConfigureAwait(false);
                }
                return (prepared, draft, (Exception)null);
            }
            catch (Exception error)
            {
                return (prepared, draft, error);
            }
        }, cancellation);
    }

    [HideFromIl2Cpp]
    private string[] AdaptiveStarterTexts(string position) => baseVoiceLines.Where(line => string.Equals(position,
        line.Position ?? RecordingCatalog.DefaultPosition(line.Scene), StringComparison.OrdinalIgnoreCase))
        .Select(line => line.Text).ToArray();

    [HideFromIl2Cpp]
    private async Task<T> TraceWriting<T>(string label, Func<Task<T>> write)
    {
        modelLog.Enqueue(FormattableString.Invariant($"{label}开始：{DateTimeOffset.UtcNow:O}"));
        try { return await write().ConfigureAwait(false); }
        catch (TextModelRejection rejection)
        {
            modelLog.Enqueue($"{label}失败。{rejection.Message}");
            throw;
        }
        finally { modelLog.Enqueue(FormattableString.Invariant($"{label}结束：{DateTimeOffset.UtcNow:O}")); }
    }

    [HideFromIl2Cpp]
    private void ResetAdaptiveBatch()
    {
        adaptiveBatchStop?.Cancel();
        adaptiveBatchDrafts.Clear();
        adaptiveBatchRetry.Reset();
    }

    [HideFromIl2Cpp]
    private void StartAdaptiveBatch((AdaptiveBatchTarget Target, int Count)[] plan, string signature, ModelChoice writer)
    {
        var style = configuration.CommentaryStyle;
        adaptiveBatchStop = CancellationTokenSource.CreateLinkedTokenSource(adaptiveStop.Token);
        var cancellation = adaptiveBatchStop.Token;
        adaptiveBatch = Task.Run(async () =>
        {
            var available = new List<AdaptiveBatchTarget>();
            var tasks = new List<AdaptiveWritingTask>();
            var blocked = new List<AdaptiveBatchTarget>();
            foreach (var (target, count) in plan)
            {
                cancellation.ThrowIfCancellationRequested();
                try { baseVoiceCache.EnsureAdaptiveCapacity(signature, target.Position, target.Retired); }
                catch (VoiceServiceException failure) when (failure.Failure == VoiceServiceFailure.Capacity)
                {
                    blocked.Add(target);
                    continue;
                }
                available.Add(target);
                tasks.Add(new AdaptiveWritingTask(target.Scene, target.Position, count,
                    AdaptiveRecordingRun.ReadKnownStatements(baseVoiceCache, signature, target.Position,
                        AdaptiveStarterTexts(target.Position), cancellation)));
            }
            var requested = tasks.Sum(task => task.Count);
            if (requested < 2)
                return (blocked.ToArray(), Array.Empty<(AdaptiveBatchTarget, BaseVoiceLine[])>(), 0);
            await CheckTranscriptReady(cancellation).ConfigureAwait(false);
            var lines = await TraceWriting($"批量写词（{requested} 条）", () =>
                AdaptiveLineWriter.WriteAsync(adaptiveWriter, writer, tasks, cancellation, style: style)).ConfigureAwait(false);
            return (blocked.ToArray(), available.Zip(lines, (target, result) => (target, result)).ToArray(), requested);
        }, cancellation);
    }

    [HideFromIl2Cpp]
    private void FinishAdaptiveBatch(float now)
    {
        if (adaptiveBatch?.IsCompleted != true)
            return;
        var work = adaptiveBatch;
        var canceled = adaptiveBatchStop.IsCancellationRequested;
        adaptiveBatch = null;
        adaptiveBatchStop.Dispose();
        adaptiveBatchStop = null;
        if (canceled)
        {
            _ = work.Exception;
            return;
        }
        if (work.IsCompletedSuccessfully)
        {
            var (blocked, drafts, requested) = work.Result;
            var writer = configuration?.SelectedTextModel;
            foreach (var target in blocked)
                adaptiveCapacity.Defer((requestedVoiceSignature, writer?.Endpoint, writer?.Model), target.Position, target.Retired, null);
            if (blocked.Length > 0)
            {
                if (adaptiveVoiceMessage != AdaptiveCapacityMessage)
                    Record(AdaptiveCapacityMessage);
                adaptiveVoiceMessage = AdaptiveCapacityMessage;
            }
            foreach (var (target, lines) in drafts)
                adaptiveBatchDrafts.Add(target, lines);
            var accepted = drafts.Sum(entry => entry.Lines.Length);
            if (requested > 0)
                Record($"批量写词已接收 {accepted}/{requested} 条，剩余缺项仍在补录计划中。");
            if (requested == 0 || accepted > 0)
            {
                adaptiveBatchRetry.Reset();
                return;
            }
        }
        else
            _ = work.Exception;
        if (adaptiveBatchRetry.Failed(now))
        {
            adaptiveVoiceMessage = "批量写词多次未完成，已有录音继续使用。重新载入设置后可重试。";
            Record(adaptiveVoiceMessage);
        }
    }

    [HideFromIl2Cpp]
    private bool TryPublishAdaptive(PreparedAdaptiveAudio prepared)
    {
        // Apply the disk snapshot before a replacement, so a queued read cannot restore the retired clip.
        if (readingPreviousVoice != null || readingVoice != null && adaptiveVoiceSignature == requestedVoiceSignature)
            return false;
        var line = prepared.Line;
        if (adaptiveRetired != null && (commentary.HasQueuedRecording(line.Position, adaptiveRetired) ||
            (speaker != null && speaker.isPlaying && playingSelection?.History.Any(part =>
                part.Name == adaptiveRetired && string.Equals(part.Position, line.Position, StringComparison.OrdinalIgnoreCase)) == true)))
            return false;
        var recording = baseVoiceCache.TryCommitAdaptive(adaptiveVoiceSignature, prepared,
            adaptiveRetired, adaptiveStop.Token, adaptiveSupersededStarter);
        if (recording == null)
            return false;
        adaptiveCapacity.Complete(adaptiveJobProfile, line.Position, adaptiveRetired);
        if (adaptiveConfigurationGeneration == configurationGeneration)
        {
            adaptiveVoiceMessage = adaptiveCapacity.HasBlocked ? AdaptiveCapacityMessage : null;
            adaptiveRetry.Reset();
            adaptiveDraft = null;
            adaptivePrepared = null;
        }
        if (adaptiveVoiceSignature == requestedVoiceSignature && requestedVoiceLibrary != null &&
            !requestedVoiceLibrary.ContainsRecording(line.Position, recording.Name))
        {
            requestedVoiceLibrary.RemoveAdaptive(line.Position, adaptiveRetired);
            requestedVoiceLibrary.Add(line.Scene, recording, line.Position);
            adaptiveInventoryRevision++;
        }
        voiceLock.PublishRecording(adaptiveVoiceSignature, line, recording, adaptiveRetired);
        if (adaptiveRequest.VoiceKey == repetitionVoice && adaptiveStatisticsGeneration == repetitionGeneration)
        {
            repetition.CurrentAdditionsNeeded(line.Position, requestedVoiceLibrary?.SentenceKeys(line.Position) ??
                Array.Empty<string>(), configuration.SentencePlaysPerMatch);
            if (adaptiveIsRepeat)
                repeatBacklog.Complete(adaptiveRequest.VoiceKey, adaptiveRequest.Position);
            if (adaptiveIsRotation)
                repetition.MarkRotated(adaptiveRequest.VoiceKey);
            SaveRepetition();
        }
        missingAudio.Complete(adaptiveRequest);
        Record($"{(adaptiveIsRotation ? "换新" : "补录")}已就绪：{line.Scene}，{line.Position}");
        return true;
    }

    [HideFromIl2Cpp]
    private bool UpdateRepeatPlan(string key)
    {
        var input = (key, repetition.Revision, Inventory: adaptiveInventoryRevision, repetition.Window, (double)configuration.SentencePlaysPerMatch,
            configuration.CrossMatchWindow, configuration.CrossMatchRepeatRatio, configuration.CrossMatchRotationGap);
        if (repeatPlanning != null)
        {
            if (!repeatPlanning.IsCompleted)
            {
                if (repeatPlanInput != input && !repeatPlanningStop.IsCancellationRequested)
                    repeatPlanningStop.Cancel();
                return false;
            }
            if (repeatPlanning.IsCompletedSuccessfully && repeatPlanInput == input)
            {
                var plan = repeatPlanning.Result;
                repeatBacklog.Replace(key, plan);
                adaptiveBatchDrafts.Retain(plan);
                lastRepeatPlan = input;
                if (plan.Length > 0)
                    Record($"重复场景补录计划已更新：{plan.Length} 类，{plan.Sum(item => item.Remaining)} 条。");
            }
            else
                _ = repeatPlanning.Exception;
            repeatPlanning = null;
            repeatPlanningStop.Dispose();
            repeatPlanningStop = null;
        }
        if (lastRepeatPlan == input)
            return true;
        if (requestedVoiceLibrary == null)
            return false;
        // Reconcile published stock on the live state before taking the background snapshot.
        RefreshSentenceAliases(requestedVoiceLibrary);
        repetition.PlanCurrent(requestedVoiceLibrary, configuration.SentencePlaysPerMatch);
        var recorded = repetition.Snapshot();
        var catalog = requestedVoiceLibrary.Snapshot();
        var target = configuration.SentencePlaysPerMatch;
        var share = configuration.CrossMatchRepeatRatio;
        var canRotate = repetition.CanRotate(key, configuration.CrossMatchRotationGap);
        var priorInventoryInput = input;
        priorInventoryInput.Inventory = lastRepeatPlan.Inventory;
        var pendingRotations = !canRotate && priorInventoryInput == lastRepeatPlan ? repeatBacklog.RotatePositions(key) : null;
        repeatPlanInput = input;
        repeatPlanningStop = CancellationTokenSource.CreateLinkedTokenSource(adaptiveStop.Token);
        var cancellation = repeatPlanningStop.Token;
        repeatPlanning = Task.Run(() => recorded.PlanCurrent(catalog, target)
            .Concat(canRotate || pendingRotations?.Count > 0
                ? catalog.SentenceRotations(recorded, target, share).Where(item => canRotate || pendingRotations.Contains(item.Position))
                : Array.Empty<RepetitionPlanItem>())
            .ToArray(), cancellation);
        return false;
    }

    [HideFromIl2Cpp]
    private MatchSignal[] ReadSignals(MatchFrame frame, bool terminalOnly)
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
            var isGoal = !terminalOnly && eventId.IsAnyTypeOfGoal();
            var playerText = terminalOnly ? null : ReadPlayerName(frame, index, matchEvent, code, team, isGoal, display);
            signals.Add(new MatchSignal(index, matchEvent.TimeSlice, code, display, team,
                playerText: playerText,
                nativePenaltyContext: !terminalOnly && eventId.TakePenalty(),
                nativeSendingOff: !terminalOnly && eventId.IsSentOffEvent(),
                nativeFreeKickTaken: !terminalOnly && eventId.ShotFreeKick(),
                nativeCornerTaken: !terminalOnly && eventId.TakeCornerKick(),
                nativeAnyGoal: isGoal));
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
        CancelTacticalRequest();
        EndLiveSpeech("退出插件");
        if (playingClip != null)
            StopPlayback(Time.unscaledTime, "退出插件");
        StopStarterWriting();
        liveDraftStop?.Cancel();
        liveDraftStop?.Dispose();
        adaptiveStop.Cancel();
        repeatPlanningStop?.Dispose();
        adaptiveBatchStop?.Dispose();
        adaptiveJobStop?.Dispose();
        adaptiveJobStop = null;
        adaptiveStop.Dispose();
        CloseSettingsPanel();
        if (settingsFont != null)
            Destroy(settingsFont);
        readingVoice?.Dispose();
        readingVoice = null;
        transcriptHttp?.Dispose();
        speechHttp?.Dispose();
    }

    private void Record(string message) => playbackLog.Write(message);
}
