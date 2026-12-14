using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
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

[BepInPlugin("fm-ai-commentary.core", "FM AI解说员", Plugin.CurrentVersion)]
public sealed class Plugin : BasePlugin
{
    internal const string CurrentVersion = "0.3.5";

    public override void Load()
    {
        Log.LogInfo("解说插件开始加载。");
        try
        {
            var probe = AddComponent<MatchPlaybackProbe>();
            probe.Startup(Path.Combine(Paths.PluginPath, "FM-AI-Commentary"), message => Log.LogWarning(message));
            Log.LogInfo("解说插件初始化完成。");
        }
        catch (Exception error)
        {
            Log.LogError($"解说插件初始化失败（{error.GetType().Name}）。");
            throw;
        }
    }
}

public sealed partial class MatchPlaybackProbe : MonoBehaviour
{
    private const string AdaptiveCapacityMessage = "语音库空间不足，部分补录暂缓。腾出空间后重新载入配置即可重试。";
    private MatchCommentary commentary;
    private readonly RecordingCatalog recordings = new(new System.Random());
    private MatchVoiceLock voiceLock;
    private readonly MissingAudio missingAudio = new();
    private PlaybackRepetition repetition = new();
    private readonly Dictionary<string, PlaybackRepetition> unreadVoiceHistories = new();
    private string repetitionVoice;
    private readonly Dictionary<string, RepetitionState> pendingHistoryWrites = new();
    private float nextHistoryWrite;
    private string pendingHistoryVoice;
    private float nextHistoryRead;
    private long repetitionGeneration;
    private RepetitionStore repetitionStore;
    private readonly RepeatBacklog repeatBacklog = new();
    private Task<(RepetitionPlanItem[] Plan, List<RotationReview> Reviews)> repeatPlanning;
    private readonly HashSet<RotationReview> lastRotationReviews = new();
    private Guid? lastRotationMatch;
    private CancellationTokenSource repeatPlanningStop;
    private (string Key, long Revision, long Inventory, int Target, int CrossWindow, double Share, int Gap, long Missing) repeatPlanInput;
    private (string Key, long Revision, long Inventory, int Target, int CrossWindow, double Share, int Gap, long Missing) lastRepeatPlan;
    private long adaptiveInventoryRevision;
    private RecordingCatalog sentenceAliasCatalog;
    private long sentenceAliasRevision;
    private readonly CancellationTokenSource adaptiveStop = new();
    private readonly HashSet<string> adaptiveAudioRejected = new(StringComparer.OrdinalIgnoreCase);
    private UsageLedger usageLedger;
    private TextModelClient adaptiveWriter;
    private VoiceTranscriptClient transcriptClient;
    private HttpClient transcriptHttp;
    private Task<(PreparedAdaptiveAudio Audio, BaseVoiceLine? Draft, Exception Failure)> adaptiveJob;
    private CancellationTokenSource adaptiveJobStop;
    private (bool Enabled, string Voice, string VoiceCredential, string Endpoint, string ApiType, string Model, string TextCredential,
        string TranscriptEndpoint, string CommentaryStyle) adaptiveRequestSettings;
    private (string Voice, string Position, string Retired, long Configuration) adaptiveDraftKey;
    private BaseVoiceLine? adaptiveDraft;
    private PreparedAdaptiveAudio adaptivePrepared;
    private MissingRecording adaptiveRequest;
    private MatchDiagnostics adaptiveDiagnostics;
    private bool adaptiveIsRepeat;
    private bool adaptiveIsRotation;
    private RepetitionPlanItem adaptiveRotationPlan;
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
    private readonly AdaptiveDraftRetries draftRetries = new();
    private AdaptiveDraftTask adaptiveTask;
    private Guid? adaptiveWritingRequest;
    private bool adaptiveSingleDraft;
    private MatchDiagnostics adaptiveBatchDiagnostics;
    private Task<(AdaptiveBatchTarget[] Blocked, (AdaptiveBatchTarget Target, int Count, BaseVoiceLine[] Lines)[] Drafts, Guid? Request)> adaptiveBatch;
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
    private readonly AdaptiveRetry starterReadyRetry = new();
    private readonly HashSet<string> starterAudioTried = new(StringComparer.Ordinal);
    private readonly HashSet<string> starterAudioReady = new(StringComparer.Ordinal);
    private string starterAudioInFlight;
    private bool starterVoicePaused;
    private bool starterWriterPaused;
    private string starterMessage;
    private ReadyStarterProfile lastReadyStarters;
    private string starterStyle;
    private bool publishingRepairedLibrary;
    private string repairedMatchVoiceKey;
    private readonly HashSet<string> repairedMatchPositions = new(StringComparer.OrdinalIgnoreCase);
    private bool RequestedLibraryIsRepairing => configuration?.ApplicableVoiceRebuild is { } plan &&
        (plan.SwitchesVoice || plan.Key == starterDrafts?.Key);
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
    private PlayerCallouts playerCallouts;
    private Guid calloutCareer = Guid.NewGuid();
    private FixtureDisplayNames? fixtureText;
    private LiveSpeechAudio liveSpeech => tacticalPreparation.Speech;
    private bool originalEndedThisFrame;
    private readonly PlaybackTimeline playbackTimeline = new();
    private (long Fixture, FixtureDisplayNames? Names, string Date)? reportedFixture;
    private MatchSnapshot diagnosticFrame;
    private string reportedGameVersion;
    private Action<string> warnPlaybackLog;
    private int tacticalTraceCount;
    private AudioClip.PCMReaderCallback livePcmReader;
    private bool observingLoads;
    private string gameDataFolder;
    private readonly MatchFactsReader matchFacts = new();
    private readonly MatchFactsReader upcoming = new();
    private SquadSnapshot earlyStats;
    private float nextUpcoming;
    private string lastUpcomingReport;
    private readonly TacticalCommentary tactics = new();
    private (string Phase, int Home, int Away, int Observations, int StatisticsRevision)? tacticalInput;
    private readonly TacticalTeamStatisticsReader tacticalStatisticsReader = new();
    private float nextTacticalStatisticsRead;
    private readonly SaveHistorySession savedCareer = new();
    private readonly MatchDateReader matchDate = new();
    private MatchBackground background;
    private BackgroundScope backgroundScope;
    private readonly BackgroundRosterWait backgroundWait = new();
    private readonly string backgroundSession = Guid.NewGuid().ToString("N");
    private long observedSaveGeneration;
    private float nextMatchContextRead;
    private bool tacticalOpportunity;
    private readonly TacticalPreparation tacticalPreparation = new();
    private IntPtr playbackController;
    private MatchStreamingBudget tacticalBudget;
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
    private readonly AdaptiveStatus adaptiveStatus = new();
    private readonly HashSet<(int Index, int Clock, string Code)> reportedSignals = new();
    private PlaybackLog playbackLog;
    private string configPath;
    private PluginConfiguration configuration;
    private string configMessage;
    private bool panelOpen;
    private UIDocument settingsHost;
    private VisualElement settingsPanel;
    private Font settingsFont;
    private FontDefinition settingsFontDefinition;
    private AudioSource speaker;
    private AudioClip playingClip;
    private readonly CalloutPolicy calloutPolicy = new();
    private FixedPlayback playingFixed;
    private Action onBodyHeard;
    private readonly RecentCommentary recentCommentary = new();
    private FMMatchUIComponent matchView;
    private bool competitionReadFailed;
    private readonly OpeningStages openingStages = new();
    private float nextFixtureNameScan;
    private float nextRosterScan;
    private float nextTrophyScan;
    private MatchCutscenePlaybackComponent trophyCutscene;
    private AggregateReading? aggregateScore;
    private (MatchPlaybackMode Mode, float Speed)? reportedPlayback;
    private (int Home, int Away)? reportedScore;
    private int lastLiveClock;
    private bool lastFrameFastForwarding;
    private bool matchViewSeen;
    private float nextAggregateScan;
    private float nextPoll;
    private float fadeStarted = -1f;

    public MatchPlaybackProbe(IntPtr pointer) : base(pointer) { }

    [HideFromIl2Cpp]
    internal void Startup(string directory, Action<string> reportLogFailure)
    {
        gameDataFolder = Path.Combine(directory, "game-data");
        warnPlaybackLog = reportLogFailure;
        playbackLog = new PlaybackLog(Path.Combine(directory, "probe.log"), reportLogFailure, wholeMatches: true);
        var applicationVersion = Application.version;
        var engineVersion = Application.unityVersion;
        var loaderVersion = typeof(Paths).Assembly.GetName().Version;
        Record(FormattableString.Invariant($"插件开始加载：{DateTimeOffset.UtcNow:O}，插件 {Plugin.CurrentVersion}，加载器 {loaderVersion}，应用版本 {applicationVersion ?? "未取得"}，引擎 {engineVersion ?? "未取得"}"));
        repetitionStore = new RepetitionStore(Path.Combine(directory, "repetition-history"));
        starterDirectory = Path.Combine(directory, "starter-drafts");
        lastReadyStarters = ReadLastStarterProfile();
        transcriptHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
        {
            Timeout = TimeSpan.FromSeconds(45),
            MaxResponseContentBufferSize = 64 * 1024,
        };
        transcriptClient = new VoiceTranscriptClient(transcriptHttp);
        var prompts = new PromptSettingsFile(directory, Record);
        baseVoiceCache = new BaseVoiceCache(Path.Combine(directory, "voice-cache"), verifyTranscript: VerifyRecordingText, prompts: prompts, reportWriting: Record);
        speechHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(25),
            MaxResponseContentBufferSize = 4 * 1024 * 1024,
        };
        usageLedger = new UsageLedger(Path.Combine(directory, "usage"), reportTextUsage: Record);
        savedCareer.LoadResult += usageLedger.ObserveLoadResult;
        speech = new DoubaoSpeechClient(speechHttp, usage =>
        {
            var type = usage.Purpose switch
            {
                SpeechPurpose.ConnectionTest => "连接测试",
                SpeechPurpose.Starter => "打底",
                SpeechPurpose.Adaptive => "普通补录",
                SpeechPurpose.PlayerName => "球员点名",
                SpeechPurpose.Streaming => "流式",
                _ => "整句录音",
            };
            Record(usage.Result == null
                ? $"豆包用量：发起，{usage.RequestId}，{type}，{usage.Characters} 估算计费字符"
                : $"豆包用量：结束，{usage.RequestId}，{type}，{usage.Result}");
            if (usage.Diagnostic != null && usage.ResponseStatus is int status)
                Record($"豆包错误：{usage.RequestId}，{type}，服务状态 {status}");
        }, usageLedger.BeginSpeech, prompts);
        playerCallouts = new PlayerCallouts(baseVoiceCache,
            (voice, line, token, match) => SynthesizeChecked(voice, line, token, SpeechPurpose.PlayerName, match), Record);
        adaptiveWriter = new TextModelClient(speechHttp, usageLedger.BeginText, Record, prompts);
        voiceLock = new MatchVoiceLock(recordings, baseVoiceCache.RememberLastVoice);
        readingPreviousVoice = Task.Run(ReadPreviousStarters);
        commentary = new MatchCommentary(
            (cue, reason) => NotePlayback(cue, null, "未播放", reason),
            reportMissing: cue => RegisterMissingRecording(cue, false),
            reportDedicatedMissing: RegisterMissingRecording,
            reportTrendQueued: cue =>
            {
                tacticalOpportunity = tacticalPreparation.Enabled;
                tactics.ObserveTrend(cue);
            }, reportHighlightQueued: tacticalPreparation.OfferHighlight,
            reportQueued: cue => NotePlayback(cue, null, "入队", MatchCommentary.RoutinePlaybackGroup(cue)));
        tacticalPreparation.ReportDiagnostic = NotePlayback;
        configPath = Path.Combine(directory, "config.json");
        LoadConfiguration();
        var useExperimentalBackground = configuration?.ExperimentalMatchBackgroundEnabled == true;
        Record($"场外背景（实验功能）：{(useExperimentalBackground ? "开启" : "关闭")}，修改配置后重启游戏生效。");
        if (useExperimentalBackground)
        {
            background = new MatchBackground(Path.Combine(directory, "background"),
                new BackgroundSearchClient(speechHttp, usageLedger.BeginBackgroundSearch), Record);
        }
        OpeningStageObserver.Install(EnterOpeningStage, Record, DisableOpening);
        try { SaveLoadObserver.Install(savedCareer); observingLoads = true; }
        catch (Exception) { Record("无法监听读档状态，智能解说继续使用比赛画面。"); }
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
        LoadPosition(CommentaryScene.ShotGoalSequence, audioRoot, "shotgoalsequence/foot");
        LoadPosition(CommentaryScene.ShotMissSequence, audioRoot, "shotmisssequence/close");
        LoadPosition(CommentaryScene.ShotMissSequence, audioRoot, "shotmisssequence/normal");
        LoadPosition(CommentaryScene.BigMiss, audioRoot, "bigmiss/reaction");
        LoadPosition(CommentaryScene.LateBigMiss, audioRoot, "latebigmiss/reaction");
        LoadPosition(CommentaryScene.VarReview, audioRoot, "varreview/offside-doubt");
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
        Record(FormattableString.Invariant($"插件初始化完成：{DateTimeOffset.UtcNow:O}，设置入口已就绪"));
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
            Record($"录音加载失败：{name}，{error.GetType().Name}");
        }
    }

    private void Update()
    {
        if (playbackLog == null)
            return;

        try
        {
            var now = Time.unscaledTime;
            ObserveAudiblePlayback(now);
            originalEndedThisFrame = false;
            if (speaker != null && !speaker.isPlaying && liveSpeech?.Started != true)
            {
                double? completedAt = null;
                if (playingFixed is { BodyHeard: false } playback && playbackTimeline.Current is { } cue &&
                    playback.CompletedSamples(fadeStarted < 0f && speaker.isActiveAndEnabled &&
                        playingClip != null && speaker.clip == playingClip && !AudioListener.pause,
                        speaker.timeSamples, AudioSettings.dspTime) is { } end)
                {
                    completedAt = Time.realtimeSinceStartupAsDouble - end.SecondsSinceEnd;
                    ObservePlaybackSamples(cue, now, end.Samples, completedAt.Value, "natural-end");
                }
                recentCommentary.MarkEnded(now);
                originalEndedThisFrame = tacticalPreparation.EndOriginal(playbackTimeline.Current,
                    Time.realtimeSinceStartupAsDouble, fadeStarted < 0f && playingFixed?.BodyHeard == true, completedAt);
                if (originalEndedThisFrame)
                    nextPoll = now;
                RecordPlaybackEnd(now, fadeStarted < 0f ? "播完" : PlaybackTimeline.FadeOutcome, natural: fadeStarted < 0f);
            }
            try
            {
                if (reportedGameVersion == null)
                    RecordGameVersion();
                var wasOpen = panelOpen;
                UpdateSettingsPanel();
                UpdateRebuildPlan();
                if (!wasOpen && panelOpen)
                    Record("解说设置面板打开成功。");
            }
            catch (Exception error)
            {
                CloseSettingsPanel();
                Record($"无法打开解说设置：{error.GetType().Name}，可再次按 F8 重试。");
            }
            PublishReadVoice(now);
            if (pendingHistoryWrites.Count > 0 && now >= nextHistoryWrite)
                RetryHistoryWrites();
            ObserveRepetitionVoice();
            UpdateAdaptiveVoice(now);
            UpdateStarterPreparation(now);
            UpdateVoiceRebuild();
            UpdateFade(now);
            if (now >= nextPoll)
            {
                var state = ReadGameState();
                var commentaryEnabled = savedCareer.ShouldPollCommentary(configuration?.Enabled ?? false,
                    state.HasValue ? state is GameState.GameWorld or GameState.Match : null, state == GameState.MainMenu);
                ObserveCareerChange();
                if (savedCareer.Pending) playerCallouts.Reset();
                else if (!commentaryEnabled) playerCallouts.Pause();
                if (observingLoads && !savedCareer.Pending && commentaryEnabled && state == GameState.GameWorld && now >= nextUpcoming)
                    ObserveUpcoming(now);
                else if (state == GameState.MainMenu && !savedCareer.Pending)
                {
                    ClearUpcoming();
                }
                if (savedCareer.Pending)
                    nextPoll = now + 0.25f;
                else if (commentaryEnabled || state == GameState.Match)
                    Poll(now, commentaryEnabled);
                else
                {
                    nextPoll = now + 0.25f;
                    if (state is GameState.GameWorld or GameState.MainMenu) namesFixture = 0;
                    usageLedger.ObserveExit(state is GameState.GameWorld or GameState.MainMenu, savedCareer.Pending, state == GameState.MainMenu);
                    if (matchViewSeen && (matchView == null || !matchView.gameObject.activeInHierarchy))
                        ResetMatchAfterExit();
                }
            }
            if (evidenceAtFullTime && commentary.HasFinished && !commentary.HasPendingClosing &&
                playbackTimeline.Current == null && liveSpeech == null && !tacticalPreparation.IsWriting)
                FinishReplayEvidence(now);
            FlushMatchFinishes();
        }
        catch (Exception error)
        {
            enabled = false;
            Record($"验证已停止：{error.GetType().Name}");
        }
    }

    [HideFromIl2Cpp]
    private void ApplyConfiguration(PluginConfiguration updated)
    {
        commentary.SetPlaybackIntervals(updated.RoutineCommentaryIntervalSeconds, updated.StateOfPlayIntervalSeconds,
            updated.TacticalAnalysisIntervalSeconds);
        tacticalBudget?.SetLimit(updated.MatchStreamingBudgetCharacters);
        configuration = updated;
        if (tacticalPreparation.Enabled != updated.SmartCommentaryActive)
        {
            if (!updated.SmartCommentaryActive && tacticalPreparation.PendingWritingId is long cue)
                playbackLog.EnqueueEvidence(playbackTimeline.Match, Time.unscaledTime, "writing-cancelled", new { cue });
            tacticalPreparation.SetEnabled(updated.SmartCommentaryActive, commentary, EndLiveSpeech);
            CaptureReplayRules(Time.unscaledTime);
        }
        if (!tacticalPreparation.Enabled)
        {
            tacticalOpportunity = false;
            if (liveSpeech is { Started: true } current)
            {
                ObserveAudiblePlayback(Time.unscaledTime);
                if (!current.Cue.IsPrematch && speaker != null) current.ObserveFirstSound(speaker.timeSamples);
                if (!current.Audible) SkipLiveSpeech("智能解说已关闭");
            }
        }
        if (!updated.Enabled) playerCallouts?.Pause();
        background?.Prepare(updated.SmartCommentaryActive ? backgroundScope : null, updated.BackgroundSearch);
    }

    [HideFromIl2Cpp]
    private void LoadConfiguration(bool refreshVoice = false)
    {
        try
        {
            var updated = PluginConfiguration.Load(configPath, lastReadyStarters);
            ApplyConfiguration(updated);
            configFileError = false;
            configMessage = updated.UpgradeNotice ?? "";
            ReadSelectedVoice(refreshVoice);
            Record("插件配置读取成功。");
            if (!string.IsNullOrEmpty(updated.UpgradeNotice)) Record(updated.UpgradeNotice);
            if (updated.RequiresVoiceApproval)
            {
                configMessage = "当前音色还未检查录音库或确认费用。请在模型配置点击「保存设置」。";
                Record(configMessage);
            }
            if (updated.VoiceRebuild != null && updated.ApplicableVoiceRebuild == null)
            {
                rebuildStatus = "原重录任务与当前模型、音色或风格不一致，已暂停并保留进度。";
                configMessage = string.IsNullOrEmpty(configMessage) ? rebuildStatus : configMessage + " " + rebuildStatus;
                Record(rebuildStatus);
            }
        }
        catch (Exception error)
        {
            configFileError = true;
            configMessage = SettingsError(error);
            Record($"插件配置读取失败：{error.GetType().Name}");
        }
    }

    [HideFromIl2Cpp]
    private void ResetAdaptiveConfiguration()
    {
        adaptiveStatus.Reset();
        adaptiveRetry.Reset();
        adaptiveBatchRetry.Reset();
        draftRetries.Reset();
        var voice = configuration?.SelectedVoice;
        var writer = configuration?.SelectedTextModel;
        var requestSettings = (configuration?.Enabled == true, StarterVoiceSignature(voice), voice?.ApiKey,
            writer?.Endpoint, writer?.ApiType, writer?.Model, writer?.ApiKey, configuration?.VoiceTranscriptEndpoint, configuration?.CommentaryStyle);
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
        if (repeatPlanningStop != null && (repeatPlanInput.Target != configuration?.SentencePlaysPerMatch ||
            repeatPlanInput.CrossWindow != configuration?.CrossMatchWindow ||
            repeatPlanInput.Share != configuration?.CrossMatchRepeatRatio ||
            repeatPlanInput.Gap != configuration?.CrossMatchRotationGap))
            repeatPlanningStop.Cancel();
        adaptiveRequestSettings = requestSettings;
        adaptiveCapacity.Reset(StarterVoiceSignature(voice), writer?.Endpoint, writer?.Model);
    }

    [HideFromIl2Cpp]
    private void ReadSelectedVoice(bool refresh = false, bool preserveLockedMatch = false)
    {
        var switchedDrafts = SelectStarterProfile(refresh);
        ResetAdaptiveConfiguration();
        if (refresh)
            StopStarterWriting();
        repetition.CrossMatchWindow = configuration?.CrossMatchWindow ?? PluginConfiguration.DefaultCrossMatchWindow;
        repetition.MinimumShare = configuration?.CrossMatchRepeatRatio ?? 1;
        baseVoiceCache.SetGeneralCapacity((configuration?.VoiceLibraryCapacityMb ??
            PluginConfiguration.DefaultVoiceLibraryCapacityMb) * 1_000_000L);
        var choice = configuration?.SelectedVoice;
        var signature = StarterVoiceSignature(choice);
        var generate = configuration?.Enabled == true && !configuration.RequiresVoiceApproval && !RequestedLibraryIsRepairing &&
            choice is { Voice.Length: > 0 } && !string.IsNullOrWhiteSpace(choice.ApiKey);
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
        starterReadyRetry.Reset();
        readingVoice?.Dispose();
        publishingRepairedLibrary = preserveLockedMatch;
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
            includeAdaptive: true, legacyVoiceKey: StarterDrafts.LegacyVoiceKey(choice?.VoiceSignature, starterStyle));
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
                if (line.Position != null && starterDrafts?.IsStarterPosition(line.Position) == true)
                    starterAudioReady.Add(line.Position);
                if (RequestedLibraryIsRepairing) return;
                var key = BaseVoiceCache.VoiceKey(requestedVoiceSignature);
                var position = line.Position ?? RecordingCatalog.DefaultPosition(line.Scene);
                if (!publishingRepairedLibrary)
                {
                    if (key != repairedMatchVoiceKey || !repairedMatchPositions.Contains(position))
                        PublishToMatch(line, recording);
                    return;
                }
                missingAudio.Complete(key, position, recording);
                if (key == voiceLock.ActiveVoiceKey)
                {
                    repairedMatchVoiceKey = key;
                    repairedMatchPositions.Add(position);
                }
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
            if (!RequestedLibraryIsRepairing)
                voiceLock.Offer(requestedVoiceSignature, requestedVoiceLibrary, complete: StarterProfileReady);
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
            readyVoiceKey: lastReadyStarters?.VoiceKey, legacyVoiceKey: lastReadyStarters?.LegacyVoiceKey);

    [HideFromIl2Cpp]
    private bool SelectStarterProfile(bool refresh)
    {
        var writer = configuration?.SelectedTextModel;
        var style = configuration?.LibraryStyle;
        var key = string.IsNullOrWhiteSpace(writer?.Endpoint) || string.IsNullOrWhiteSpace(writer.Model)
            ? null : !string.IsNullOrEmpty(configuration.StarterLibraryKey) ? configuration.StarterLibraryKey :
                starterDrafts != null && starterStyle == style ? starterDrafts.Key :
                StarterDrafts.ResolveKey(starterDirectory, writer, configuration.TextModels, style, lastReadyStarters);
        starterStyle = style;
        if (key == starterDrafts?.Key && !refresh)
        {
            if (key == null)
                starterMessage = "请配置写词模型，首次准备将自动开始。";
            return false;
        }
        StopStarterWriting();
        starterDrafts = key == null ? null : new StarterDrafts(starterDirectory, key);
        baseVoiceLines = starterDrafts?.Ordinary ?? Array.Empty<BaseVoiceLine>();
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
    private void RememberReadyStarterProfile(float now)
    {
        if (!StarterProfileReady || !starterReadyRetry.MayAttempt(now))
            return;
        var ready = new ReadyStarterProfile(starterDrafts.Key, BaseVoiceCache.VoiceKey(requestedVoiceSignature), starterStyle,
            StarterDrafts.LegacyVoiceKey(requestedVoiceChoice?.VoiceSignature, starterStyle));
        if (ready == lastReadyStarters)
            return;
        if (!StarterDrafts.TryRememberReady(starterDirectory, ready))
        {
            var paused = starterReadyRetry.Failed(now);
            Record(paused ? "无法保存录音就绪记录，暂停重试，已准备好的录音可继续使用。" :
                "无法保存录音就绪记录，稍后重试，已准备好的录音可继续使用。");
            return;
        }
        starterReadyRetry.Reset();
        lastReadyStarters = ready;
        Record("首批固定录音已准备完成。");
    }

    private bool StarterProfileReady => starterDrafts != null && starterAudioReady.Count == StarterDrafts.OrdinaryCount;

    [HideFromIl2Cpp]
    private string StarterVoiceSignature(ModelChoice voice) => voice == null ? null :
        StarterDrafts.VoiceSignature(voice.VoiceSignature, starterDrafts?.Key);

    [HideFromIl2Cpp]
    private void UpdateStarterPreparation(float now)
    {
        if (starterDrafts == null)
            return;
        if (configuration?.ApplicableVoiceRebuild != null)
        {
            if (!RequestedLibraryIsRepairing) RememberReadyStarterProfile(now);
            return;
        }
        RememberReadyStarterProfile(now);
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
        if (starterMessage == null || !starterRetry.HasFailures)
            starterMessage = $"固定文稿 {current.Words}/{StarterDrafts.OrdinaryCount}，录音 {ready}/{StarterDrafts.OrdinaryCount}。";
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
        if (starterWriterPaused || starterWriting != null || adaptiveJob != null || adaptiveBatch != null ||
            !starterRetry.MayAttempt(now) ||
            current.Words == StarterDrafts.OrdinaryCount || StarterProfileReady || readingVoice != null && starterAudioInFlight == null)
            return;
        var writer = configuration.SelectedTextModel;
        var style = configuration.CommentaryStyle;
        var urgent = missingAudio.Next(voiceKey, position => !starterAudioReady.Contains(position) && current.IsUnwrittenStarter(position))?.Position;
        starterTasks = current.Next(urgent, starterAudioReady);
        if (starterTasks.Length == 0)
            return;
        starterStop = CancellationTokenSource.CreateLinkedTokenSource(adaptiveStop.Token);
        var tasks = starterTasks;
        var token = starterStop.Token;
        starterWriting = TraceWriting($"首批文稿写词（{tasks.Sum(task => task.Count)} 条）",
            () => AdaptiveLineWriter.WriteAsync(adaptiveWriter, writer, tasks, token, immediate: urgent != null, style: style), diagnostics, now);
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
    private void LoadSettingsFont()
    {
        if (settingsFont != null)
            return;
        try
        {
            settingsFont = Font.CreateDynamicFontFromOSFont("Microsoft YaHei UI", 16);
            if (settingsFont == null)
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

    private void ObserveCareerChange()
    {
        if (observedSaveGeneration != savedCareer.Generation)
        {
            observedSaveGeneration = savedCareer.Generation;
            calloutCareer = Guid.NewGuid();
            ClearUpcoming();
            openingStages.Reset();
            namesFixture = 0;
            ClearMatchPresentationData();
            commentary.Reset();
        }
    }

    private void Poll(float now, bool commentaryEnabled)
    {
        nextPoll = tacticalPreparation.FollowUpDeadline.HasValue ? now :
            now + (liveSpeech != null || tacticalPreparation.HasFollowUp ? 0.05f : 0.25f);
        var fadeAfterViewChange = false;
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
            if (!commentaryEnabled && matchView == null) return;
            var observedFixture = ReadFixtureId(out var observedController);
            var closing = KeepClosingAcrossViewChange(observedFixture, observedController);
            if (commentaryEnabled && matchView == null && (closing || TryPlayClosingAfterViewChange(now, observedFixture, observedController)))
                return;
            if (matchView == null && IsOpeningIntroductionPlaying() &&
                ReadGameState() is null or GameState.Match)
                return;
            fadeAfterViewChange = commentaryEnabled && !closing && !IsOpeningIntroductionPlaying();
            if (matchView == null)
            {
                if (commentaryEnabled && !closing && speaker != null && speaker.isPlaying && fadeStarted < 0f)
                    Fade(now);
                ResetMatchAfterExit();
                EndLiveSpeech("离开比赛");
                nextPoll = now + 1f;
                return;
            }
        }

        matchViewSeen = true;
        var matchId = ReadFixtureId(out var matchController);
        var frame = matchView.m_currentMatchFrame;
        if (frame == null)
        {
            var lineup = OpeningStages.AllowsSpeech(openingStages.For(matchId, matchController?.Pointer ?? IntPtr.Zero)) && !AtFullTime();
            CaptureUsageTeams(matchId, now, beforeKickoff: lineup);
            if (matchId > 0 && !savedCareer.Pending && ReadGameState() == GameState.Match &&
                ReadFinalScore() is { Clock: >= 22500 } final)
            {
                usageLedger.ConfirmFullTime(matchId, final.Home, final.Away);
                savedCareer.Data?.Finish(matchId, final.Home, final.Away);
            }
            if (!commentaryEnabled) return;
            if (ClosingWithoutFrame(matchId, matchController, now) is { } closing)
            {
                ObservePlayback(closing, now, keepTacticalTiming: false);
                return;
            }
            if (lineup || matchId > 0)
            {
                var startsAgain = lineup && commentary.IsNewLiveOpening(0, 0, 0, MatchMode.Idle);
                if (voiceLock.ObserveMatch(matchId, startsAgain) || startsAgain)
                {
                    ClearMatchPresentationData();
                    commentary.Reset();
                }
                PrepareMatchNames(now, lastLiveClock == 0);
                ObserveMatchContext(matchController, now);
                RecordFixture(matchId);
            }
            if (lineup || matchId > 0 && lastLiveClock == 0 && !commentary.HasFinished && !AtFullTime())
            {
                var ready = openingStages.For(matchId, matchController?.Pointer ?? IntPtr.Zero) != OpeningStage.Live && PrepareIntroduction(matchController, matchId);
                var competition = ReadCompetition();
                ObservePlayback(new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), competition,
                    aggregate: ReadAggregateScore(now, competition, (0, 0)), weather: ReadWeather())
                    { Identity = ReadMatchIdentity(matchController), PreparingLineup = ready, Stage = openingStages.For(matchId, matchController?.Pointer ?? IntPtr.Zero) }, now);
            }
            else if (!IsOpeningIntroductionPlaying() && !KeepClosingAcrossViewChange(matchId, matchController) &&
                !TryPlayClosingAfterViewChange(now, matchId, matchController) && !KeepSpeakingWithoutFrame(matchId, matchController, now))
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
        var kickoff = mode != MatchMode.Replay && frame.CurrentTimeSlice is >= 0 and <= 60 && HasOpeningKickoff(frame);
        var atFullTime = frame.CurrentTimeSlice >= 22500 && mode != MatchMode.Replay && AtFullTime();
        usageLedger.ObserveMatch(matchId, frame.CurrentTimeSlice, frame.HomeGoals, frame.AwayGoals, mode, kickoff, atFullTime);
        if (mode != MatchMode.Replay && (kickoff || frame.CurrentTimeSlice > 0))
            EnterOpeningStage(matchController, OpeningStage.Live);
        var stage = openingStages.For(matchId, matchController?.Pointer ?? IntPtr.Zero);
        var atLineup = mode == MatchMode.Idle && OpeningStages.AllowsSpeech(stage);
        if (mode != MatchMode.Replay) CaptureUsageTeams(matchId, now, atLineup);
        if (!commentaryEnabled) return;
        var gameSpeed = MathF.Round(frame.CurrentPlaybackSpeed, 2);
        var normalHighlightSpeed = mode == MatchMode.Highlights ? ReadNormalHighlightSpeed() : null;
        var fastForwarding = MatchCommentary.IsFastForwarding(mode, gameSpeed, normalHighlightSpeed);
        if (fadeAfterViewChange && !IsSameAutomaticAdvance(matchId, matchController, fastForwarding) &&
            speaker != null && speaker.isPlaying && fadeStarted < 0f)
            Fade(now);

        var openingAfterOldMatch = commentary.IsNewLiveOpening(frame.CurrentTimeSlice, frame.HomeGoals, frame.AwayGoals, mode);
        if (voiceLock.ObserveMatch(matchId, openingAfterOldMatch))
        {
            ClearMatchPresentationData();
            commentary.Reset();
        }
        else if (openingAfterOldMatch)
            ClearMatchPresentationData();
        var jumped = MatchCommentary.IsPlaybackClockJump(lastLiveClock, frame.CurrentTimeSlice,
            mode != MatchMode.Replay && (fastForwarding || lastFrameFastForwarding));
        lastFrameFastForwarding = fastForwarding;
        var keepTacticalTiming = !jumped &&
            MatchCommentary.CanUseTacticalPlaybackSpeed(mode, gameSpeed, normalHighlightSpeed);
        if (mode != MatchMode.Replay && frame.CurrentTimeSlice < lastLiveClock)
        {
            playbackLog.EnqueueEvidence(playbackTimeline.Match, now, "clock-rewind", new
            {
                from = lastLiveClock, to = frame.CurrentTimeSlice,
            });
        }
        if (jumped)
        {
            if (liveSpeech is { Started: true, Cue.IsPrematch: false })
                EndLiveSpeech("比赛跳转");
            else if (mode != MatchMode.Replay && frame.CurrentTimeSlice < lastLiveClock &&
                     playbackTimeline.Current != null)
                StopPlayback(now, "比赛跳转");
        }
        if (mode != MatchMode.Replay)
            lastLiveClock = frame.CurrentTimeSlice;
        if (reportedPlayback is not { } previousPlayback || previousPlayback.Mode != gameMode ||
            !Mathf.Approximately(previousPlayback.Speed, gameSpeed))
        {
            reportedPlayback = (gameMode, gameSpeed);
            RecordMatch(FormattableString.Invariant($"比赛播放状态：{gameMode}，速度 {gameSpeed:0.##}，{frame.CurrentTimeSlice}，场次 {playbackTimeline.Match:N}"));
        }
        if (mode != MatchMode.Replay && reportedScore != (frame.HomeGoals, frame.AwayGoals))
        {
            reportedScore = (frame.HomeGoals, frame.AwayGoals);
            RecordMatch($"现场比分：{frame.HomeGoals} 比 {frame.AwayGoals}，比赛时刻 {frame.CurrentTimeSlice}，{gameMode}，场次 {playbackTimeline.Match:N}");
        }
        PrepareMatchNames(now, frame.CurrentTimeSlice == 0 && !kickoff && mode == MatchMode.Idle);
        ObserveMatchContext(matchController, now);
        RecordFixture(matchId);
        playbackController = matchController?.Pointer ?? IntPtr.Zero;
        EnsureMatchBudget();
        var preparing = stage != OpeningStage.Live && frame.CurrentTimeSlice == 0 && mode == MatchMode.Idle && !kickoff &&
            PrepareIntroduction(matchController, matchId);
        var signals = ReadSignals(frame, mode);
        foreach (var signal in signals)
            if (reportedSignals.Add((signal.Index, signal.Clock, signal.Code)))
                RecordMatch(FormattableString.Invariant($"已读到比赛事件：{signal.Code}，{signal.Clock}，编号 {signal.Index}，场次 {playbackTimeline.Match:N}，{DateTimeOffset.UtcNow:O}，运行秒 {now:F3}，模式 {gameMode}，快进 {fastForwarding}"));

        var matchCompetition = ReadCompetition();
        var needLeagueFixture = atFullTime && !commentary.HasFinished || frame.CurrentTimeSlice <= 60 || signals.Any(signal => MatchSignal.IsFinalResult(signal.Code));
        var leg = (frame.HomeGoals, frame.AwayGoals);
        var total = mode == MatchMode.Replay ? aggregateScore?.For(leg) : ReadAggregateScore(now, matchCompetition, leg);
        var snapshot = new MatchSnapshot(frame.CurrentTimeSlice, frame.HomeGoals, frame.AwayGoals, mode, signals, matchCompetition,
            false,
            frame.CurrentTimeSlice >= 22000 && ReadTrophyCutscene(now),
            total,
            atLineup || preparing ? ReadWeather() : "",
            needLeagueFixture ? ReadLeagueFixture() : null) { Stage = mode == MatchMode.Replay ? OpeningStage.Unknown : stage, PreparingLineup = preparing, FastForwarding = fastForwarding && !atLineup && !preparing, Identity = ReadMatchIdentity(matchController), AtFullTime = atFullTime, AggregatePending = aggregateScore.HasValue && !total.HasValue };
        ObservePlayerCallouts(snapshot, now);
        if (tactics.Observe(snapshot))
        {
            DiscardUnplayedAnalysis();
            tacticalInput = null;
            tacticalOpportunity = false;
            tacticalPreparation.ConsumeWhole();
        }
        if (mode == MatchMode.Idle && !atLineup && frame.CurrentTimeSlice > 0 && now >= nextTacticalStatisticsRead &&
            LiveSpeechTransition.NeedsStatisticsRefresh(tacticalBudget, liveSpeech) && ReadTacticalVoice() != null)
        {
            nextTacticalStatisticsRead = now + 0.5f;
            if (tacticalStatisticsReader.Read(snapshot, matchView.m_controller) is { } statistics)
            {
                var priorRevision = tactics.StatisticsRevision;
                tactics.ObserveStatistics(statistics);
                if (tactics.StatisticsRevision != priorRevision)
                    playbackLog.EnqueueEvidence(playbackTimeline.Match, now, "statistics", new
                    {
                        statistics.Clock, statistics.HomeGoals, statistics.AwayGoals, statistics.Home, statistics.Away, statistics.PlayerRatings,
                    });
            }
        }
        var wasFinished = commentary.HasFinished;
        CaptureNativeHighlight(frame, now);
        ObservePlayback(snapshot, now, snapshot.BeforeOpening || keepTacticalTiming, nativeFrame: true);
        if (atFullTime && !savedCareer.Pending)
            savedCareer.Data?.Finish(matchId, frame.HomeGoals, frame.AwayGoals);
        if (mode != MatchMode.Replay && frame.CurrentTimeSlice >= 22500 && !wasFinished && commentary.HasFinished)
            usageLedger.ConfirmFullTime(matchId, frame.HomeGoals, frame.AwayGoals);
    }

    [HideFromIl2Cpp]
    private bool KeepSpeakingWithoutFrame(long matchId, MatchPlaybackController controller, float now)
    {
        if (!IsSameAutomaticAdvance(matchId, controller) || playbackTimeline.Current == null)
            return false;
        if (liveSpeech is { Started: true })
            AdvanceLiveSpeech(now);
        return true;
    }

    [HideFromIl2Cpp]
    private bool IsSameAutomaticAdvance(long matchId, MatchPlaybackController controller, bool fastForwarding = false) =>
        (fastForwarding || lastFrameFastForwarding) &&
        (matchId > 0 ? matchId == voiceLock.MatchId : controller != null && controller.Pointer == playbackController) &&
        ReadGameState() is null or GameState.Match;

    [HideFromIl2Cpp]
    private static GameState? ReadGameState()
    {
        try
        {
            return MultiplayerManager.Exists() ? MultiplayerManager.Instance.GameState : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    [HideFromIl2Cpp]
    private void ResetMatchAfterExit()
    {
        var state = ReadGameState();
        if (state is GameState.GameWorld or GameState.MainMenu) namesFixture = 0;
        usageLedger.ObserveExit(state is GameState.GameWorld or GameState.MainMenu, savedCareer.Pending, state == GameState.MainMenu);
        if (usageLedger.RetainingFailedLoad) return;
        bool? stillInMatch = state.HasValue ? state == GameState.Match : null;
        if (matchViewSeen)
            commentary.ResetAfterExit(stillInMatch, () =>
            {
                matchViewSeen = false;
                openingStages.Reset();
                voiceLock.ObserveMatch(0, startsAgain: true);
                ClearMatchPresentationData(stopCurrentRecording: false);
            });
        if (state == GameState.MainMenu)
            ClearFormAtMainMenu();
    }

    [HideFromIl2Cpp]
    private void EnsureMatchBudget()
    {
        if (tacticalBudget != null || configuration == null) return;
        tacticalBudget = new MatchStreamingBudget(configuration.MatchStreamingBudgetCharacters);
        Record($"本次进场流式配音额度：已用 0 / {tacticalBudget.Limit} 估算计费字符。");
    }

    [HideFromIl2Cpp]
    private bool PrepareIntroduction(MatchPlaybackController controller, long matchId)
    {
        if (matchId <= 0 || savedCareer.Pending || controller == null) return false;
        matchFacts.Observe(controller, matchId, this);
        if (matchFacts.Names is { } names) fixtureText = names;
        if (fixtureText is not { Home.Length: > 0, Away.Length: > 0, Competition.Length: > 0 } ||
            !MatchPlayer.ConfirmedLineup(roster)) return false;
        usageLedger.ObserveTeams(matchId, fixtureText.Value.Home, fixtureText.Value.Away, beforeKickoff: true);
        EnsureMatchBudget();
        voiceLock.ForMatch(requestedVoiceSignature);
        return true;
    }

    [HideFromIl2Cpp]
    private void ResetTacticalMatch()
    {
        tacticalPreparation.CancelWriting("比赛切换");
        tacticalInput = null;
        matchFacts.Reset();
        tacticalStatisticsReader.Reset();
        matchDate.Reset();
        backgroundScope = null;
        background?.Prepare(null, configuration?.BackgroundSearch);
        nextMatchContextRead = 0;
        tacticalBudget = null;
        playbackController = IntPtr.Zero;
        nextTacticalStatisticsRead = 0;
        tacticalOpportunity = false;
        tacticalPreparation.Reset();
        tactics.Reset();
        commentary.DiscardTactics();
        EndLiveSpeech("比赛切换");
    }

    [HideFromIl2Cpp]
    private void ClearMatchPresentationData(bool stopCurrentRecording = true)
    {
        playerCallouts.Reset();
        lastLiveClock = 0;
        lastFrameFastForwarding = false;
        ResetTacticalMatch();
        if (stopCurrentRecording && playbackTimeline.Current != null)
            StopPlayback(Time.unscaledTime, "离开本场比赛");
        FinishReplayEvidence(Time.unscaledTime);
        retainedMatchVoice = null;
        retainedMatchVoiceKey = null;
        repairedMatchVoiceKey = null;
        repairedMatchPositions.Clear();
        recentCommentary.Clear();
        repetition.BeginMatch();
        aggregateScore = null;
        nextAggregateScan = 0;
        trophyCutscene = null;
        nextTrophyScan = 0;
        reportedPlayback = null;
        reportedScore = null;
        reportedFixture = null;
        diagnosticFrame = null;
        playbackTimeline.NextMatch();
        adaptiveWriter.Prompts.Attach(null, 0);
        diagnostics = null;
        evidenceCatalogs.Clear();
        evidenceConfiguration = null;
        evidenceMatchStarted = false;
        evidenceSawOpening = false;
        evidenceAtFullTime = false;
        evidenceContinuity = new MatchLogContinuity();
        evidenceMatchSealed = false;
        previousHighlightEvidence = null;
        reportedSignals.Clear();
        reportedScorers.Clear();
        roster = Array.Empty<MatchPlayer>();
        fixtureText = null;
        nextFixtureNameScan = 0;
        nextRosterScan = 0;
    }

    [HideFromIl2Cpp]
    private bool KeepClosingAcrossViewChange(long observedFixture, MatchPlaybackController controller)
    {
        var scene = playbackTimeline.Current?.Scene;
        return speaker != null && speaker.isPlaying && IsSameClosingView(observedFixture, controller) &&
            MatchCommentary.KeepClosing(scene, ReadGameState() is null or GameState.Match, voiceLock.MatchId, observedFixture);
    }

    [HideFromIl2Cpp]
    private MatchSnapshot ClosingWithoutFrame(long matchId, MatchPlaybackController controller, float now)
    {
        if (controller == null || controller.Pointer != playbackController || matchId <= 0 || matchId != voiceLock.MatchId ||
            ReadGameState() != GameState.Match || ReadFinalScore() is not { } score) return null;
        var leg = (score.Home, score.Away);
        (int Home, int Away)? total = null;
        if (aggregateScore is { } known)
        {
            total = known.For(leg) ?? ReadAggregateScore(now, ReadCompetition(), leg, requireCurrent: true);
            if (!total.HasValue) return null;
        }
        return commentary.ClosingAfterViewChange(true, matchId, matchId, score, total, ReadTrophyCutscene(now));
    }

    [HideFromIl2Cpp]
    private bool TryPlayClosingAfterViewChange(float now, long observedFixture, MatchPlaybackController controller)
    {
        if (speaker == null || speaker.isPlaying || !IsSameClosingView(observedFixture, controller) ||
            commentary.ClosingAfterViewChange(ReadGameState() is null or GameState.Match, voiceLock.MatchId, observedFixture) is not { } closing)
            return false;
        ObservePlayback(closing, now, keepTacticalTiming: false);
        return true;
    }

    [HideFromIl2Cpp]
    private bool IsSameClosingView(long observedFixture, MatchPlaybackController controller) =>
        controller == null || controller.Pointer == playbackController || observedFixture > 0;

    [HideFromIl2Cpp]
    private bool IsOpeningIntroductionPlaying() => commentary.IsOpeningIntroductionPlaying(speaker != null && speaker.isPlaying);

    [HideFromIl2Cpp]
    private void ObservePlayerCallouts(MatchSnapshot snapshot, float now) =>
        playerCallouts.Observe(snapshot, roster, ReadTacticalVoice(), usageLedger.MatchForFixture(voiceLock.MatchId),
            calloutCareer, diagnostics, now);

    [HideFromIl2Cpp]
    private void ObservePlayback(MatchSnapshot snapshot, float now, bool keepTacticalTiming = true, bool nativeFrame = false)
    {
        diagnosticFrame = snapshot;
        if (!nativeFrame) ObservePlayerCallouts(snapshot, now);
        CaptureReplayInputs(snapshot, now, keepTacticalTiming, nativeFrame);
        var statisticsRevision = tactics.CurrentStatisticsRevision(snapshot);
        if (!keepTacticalTiming || snapshot.Mode == MatchMode.Replay)
            tacticalPreparation.ForgetHighlight("进入回放或失去正常播放时机");
        if (!keepTacticalTiming)
            commentary.DiscardTactics(keepAnalysis: true);
        if (tacticalInput is { } timed && snapshot.Mode != MatchMode.Replay &&
            (timed.Home != snapshot.HomeGoals || timed.Away != snapshot.AwayGoals))
            commentary.DiscardTactics();
        if (liveSpeech is { } held &&
            (held.Started ? !commentary.CanContinueTactical(held.Cue, snapshot, keepTacticalTiming) :
                ReadTacticalVoice() == null || !commentary.TacticalContentApplies(held.Cue, snapshot, statisticsRevision)))
            EndLiveSpeech("智能解说资料已过时");

        var playing = speaker != null && speaker.isPlaying;
        var waiting = liveSpeech is { Started: false } ? liveSpeech : null;
        if (waiting != null)
            ReportSpeechReady(waiting, now);
        var wasDeferred = waiting?.Deferred == true;
        var followUpDeadline = tacticalPreparation.FollowUpDeadline;
        var immediateFollowUp = originalEndedThisFrame && tacticalPreparation.FollowUpHasNoWait;
        CaptureSelectionHistory(now);
        var decisionBudget = tacticalBudget?.ReadState();
        var canRequest = tacticalPreparation.Enabled && decisionBudget?.CanRequest == true;
        if (decisionBudget.HasValue)
            playbackLog.EnqueueEvidence(playbackTimeline.Match, now, "decision-budget", new
            {
                decisionBudget.Value.Used, decisionBudget.Value.Limit, CanRequest = canRequest,
            });
        var decision = tacticalPreparation.Observe(commentary, snapshot, now, playing,
            cue => ReplayCatalog(cue, now).HasRecording(cue),
            line => CanUseLiveSentence(line) && !recentCommentary.WouldRepeat(line.Speech, now),
            keepTacticalTiming, canRequest, out var readiness, CanPrepareTacticalLine,
            followUpNow: immediateFollowUp ? followUpDeadline : Time.realtimeSinceStartupAsDouble,
            onRejectedDraft: StopTacticalIfUnaffordable);
        if (commentary.WaitingForGoalDetails(now))
            nextPoll = Math.Min(nextPoll, now + 0.05f);
        if (liveSpeech is { Started: true })
        {
            if (decision.StopCurrent || decision.FadeCurrent)
            {
                if (decision.Next is { } replacement && playbackTimeline.Current is { } current)
                    RecordCueEvidence(current, now, "接管", "比赛事件接管", replacement: replacement);
                EndLiveSpeech(decision.Next is { } takeover ? $"比赛事件接管，{takeover.DiagnosticReference}" : "比赛事件接管");
            }
            else if (decision.Next == null)
                AdvanceLiveSpeech(now);
        }
        else if (waiting != null)
        {
            if (!commentary.TacticalContentApplies(waiting.Cue, snapshot, statisticsRevision) ||
                commentary.TacticalLineObsolete(waiting.Cue, now, decision.Next))
                EndLiveSpeech("智能解说资料已过时");
            else if (readiness is LiveSpeechReadiness.Unavailable or LiveSpeechReadiness.Expired or LiveSpeechReadiness.Repeated)
                EndLiveSpeech(LiveSpeechRejection(readiness.Value));
            else if (ReferenceEquals(decision.Next, waiting.Cue))
            {
                AdvanceLiveSpeech(now, waiting.Cue.TacticalTopic != null && !immediateFollowUp ? followUpDeadline : null);
                UpdateTactics(snapshot, now, keepTacticalTiming);
                return;
            }
            else
            {
                if (decision.Next != null || playing || !keepTacticalTiming || !commentary.CanStartPreparedTactical(waiting.Cue, now))
                    waiting.Deferred = true;
                if (waiting.Deferred && !wasDeferred)
                    NotePlayback(waiting.Cue, now, "延后", waiting.Ready ? "声音已就绪，等待可开口" : "声音仍在准备");
            }
        }
        if (decision.StopCurrent && speaker != null && speaker.isPlaying && liveSpeech is not { Started: true })
        {
            if (decision.Next is { } takeover && playbackTimeline.Current is { } current)
                RecordCueEvidence(current, now, "接管", "比赛事件接管", replacement: takeover);
            StopPlayback(now, decision.Next is { } replacement ? $"比赛事件接管，{replacement.DiagnosticReference}" : "比赛信号停止当前播报");
        }
        if (decision.FadeCurrent && fadeStarted < 0f && liveSpeech is not { Started: true })
            Fade(now);
        if (decision.Next is { } next)
        {
            var activeRecordings = ReplayCatalog(next, now);
            ObserveRepetitionVoice();
            CaptureSelectionHistory(now);
            if (!Play(next, activeRecordings, now, snapshot.Mode))
                commentary.MarkPlaybackFailed(speaker != null && speaker.isPlaying);
        }
        UpdateTactics(snapshot, now, keepTacticalTiming);
    }

    [HideFromIl2Cpp]
    private void UpdateTactics(MatchSnapshot snapshot, float now, bool keepTiming)
    {
        var voice = ReadTacticalVoice();
        if (!tacticalPreparation.Enabled) return;
        if (tacticalBudget?.CanRequest != true || configuration?.TacticalAnalysisMaxCharacters == 0 || voice == null)
        {
            if (liveSpeech == null)
                tacticalPreparation.CancelFollowUp("配音设置或额度不可用");
            tacticalPreparation.CancelWriting("配音设置或额度不可用");
            tacticalPreparation.ForgetHighlight("配音设置或额度不可用");
            tacticalOpportunity = false;
            return;
        }
        if (!keepTiming || snapshot.Mode == MatchMode.Replay)
        {
            tacticalPreparation.ForgetHighlight("进入回放或失去正常播放时机");
            tacticalOpportunity = false;
            return;
        }

        var phase = commentary.TacticalPhase(snapshot);
        var input = (Phase: phase, Home: snapshot.HomeGoals, Away: snapshot.AwayGoals, Observations: tactics.ObservationCount,
            StatisticsRevision: tactics.CurrentStatisticsRevision(snapshot));
        var newWhole = phase != null && (input.Observations > 0 || input.StatisticsRevision > 0) && tacticalInput != input &&
            (tactics.HasNewCurrentStatistics(snapshot, tacticalInput?.StatisticsRevision) || tacticalOpportunity ||
                (phase is "中场" or "加时中场" or "终场") && tacticalInput?.Phase != phase);
        if (newWhole)
            tacticalPreparation.OfferWhole();
        if (phase != null)
            tacticalInput = input;
        tacticalOpportunity = false;

        tacticalPreparation.AdvanceWriting(commentary, snapshot, now, input.StatisticsRevision,
            cue => PrepareTacticalSpeech(cue, voice, now),
            error => Record($"智能解说写词失败：{TextFailureForDiagnostics(error)}"),
            maxCharacters: configuration.TacticalAnalysisMaxCharacters);
        if (phase == "赛前" && !MatchPlayer.ConfirmedLineup(roster)) return;
        if (configuration.SelectedTextModel is { } writer &&
            tacticalPreparation.TryStartWriting(commentary, snapshot, now, input.StatisticsRevision,
                async (writingCue, topic, token, explainCancellation, finishSentRequest) =>
                {
                    var diagnosticMatch = writingCue.DiagnosticMatch ?? playbackTimeline.Match;
                    using var activity = diagnostics?.Begin(now, writingCue.DiagnosticId);
                    var elapsed = System.Diagnostics.Stopwatch.StartNew();
                    if (topic is { } item)
                        Record($"智能解说写词：精彩镜头，事件 {item.Cue.SignalIndex}，比赛时刻 {item.Cue.Clock}");
                    var scope = backgroundScope;
                    var materials = tactics.BackgroundAtOpening(background, scope, snapshot, topic?.Cue, phase, roster, scope?.Saved);
                    Record($"智能解说写词资料：比赛时刻 {snapshot.Clock}，可选背景 {materials?.Render(configuration.MatchBackgroundMaxCharacters).EnumerateRunes().Count() ?? 0} 字。");
                    var limit = configuration.TacticalAnalysisMaxCharacters;
                    void ReportLength(string text, string result)
                    {
                        var normalized = AdaptiveLineWriter.NormalizeDraftText(text ?? "");
                        Record($"智能解说长度：提示 {limit / 2}，正文 {normalized.Length}，计费 {DoubaoSpeechClient.EstimateBillableCharacters(normalized)}，上限 {limit}，{result}。");
                    }
                    var draft = await tactics.WriteAsync(adaptiveWriter, writer, snapshot, phase, fixtureText, roster,
                        token, configuration.CommentaryStyle, topic, limit,
                        matchDate.Date, materials, explainCancellation, finishSentRequest, configuration.MatchBackgroundMaxCharacters,
                        (facts, context) => playbackLog.EnqueueEvidence(diagnosticMatch,
                            now, "writing-input", new { cue = writingCue.DiagnosticId, originalCue = topic?.Cue.DiagnosticId,
                                previous = topic?.OriginalText, facts, context }),
                        (text, reason) =>
                        {
                            ReportLength(text, reason);
                            PlaybackTimeline.RecordWritingRejection(playbackLog,
                                diagnosticMatch, writingCue.DiagnosticId,
                                now + elapsed.Elapsed.TotalSeconds, text, reason);
                        },
                        prematchFacts: phase == "赛前" ? DescribePrematch() : null,
                        usageMatch: phase == "赛前" ? usageLedger.MatchForFixture(voiceLock.MatchId) : null)
                        .ConfigureAwait(false);
                    if (draft != null) ReportLength(draft.Text, "通过");
                    playbackLog.EnqueueEvidence(diagnosticMatch, now + elapsed.Elapsed.TotalSeconds,
                        "writing-return", new { cue = writingCue.DiagnosticId, text = draft?.Text,
                            line = draft?.Id, delivery = draft?.Delivery, canDefer = draft?.CanDeferAcrossHighlight });
                    Record(draft == null ? $"智能解说写词结果：比赛时刻 {snapshot.Clock}，未形成可播台词。" :
                        $"智能解说写词结果：比赛时刻 {snapshot.Clock}，台词 {draft.Id}。");
                    return draft;
                }, configuration.HighlightFollowUpWindowSeconds))
            nextPoll = Math.Min(nextPoll, now + 0.05f);
    }

    [HideFromIl2Cpp]
    private LiveSpeechAudio PrepareTacticalSpeech(CommentaryCue cue, ModelChoice voice, float now)
    {
        var line = cue.LiveLine;
        if (!CanUseTacticalText(line))
            return null;

        var capture = configuration?.CaptureLiveSpeech == true && tacticalTraceCount < 4;
        var budget = tacticalBudget;
        using var activity = diagnostics?.Begin(now, cue.DiagnosticId);
        var audio = new LiveSpeechAudio(speech, voice, cue, line, capture,
            characters => ReserveTacticalSpeech(budget, line.Speech, characters),
            onUndispatched: characters => tacticalPreparation.ReleaseUnsentSpeech(line.Speech, budget, characters),
            matchId: cue.IsPrematch ? usageLedger.MatchForFixture(voiceLock.MatchId) : null);
        nextPoll = Math.Min(nextPoll, now + 0.05f);
        if (audio.Dispatched is { } usage)
            NotePlayback(cue, now, "配音已发出", $"请求 {usage.RequestId}，{line.Id}，{usage.Characters} 估算计费字符");
        Record($"流式请求：{line.Id}，{cue.Source}，{cue.Clock}");
        NotePlayback(cue, now, "请求", "等待声音");
        return audio;
    }

    [HideFromIl2Cpp]
    private void DiscardUnplayedAnalysis()
    {
        tacticalPreparation.CancelFollowUp("比赛资料或设置已更新");
        tacticalPreparation.CancelWriting("比赛资料或设置已更新");
        commentary.DiscardTacticalAnalysis();
        if (liveSpeech is { Started: false })
            EndLiveSpeech("智能解说资料已更新");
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
    private bool ReserveTacticalSpeech(MatchStreamingBudget budget, SpokenLine line, int characters)
    {
        if (characters <= configuration.TacticalAnalysisMaxCharacters && budget != null && budget == tacticalBudget && tacticalPreparation.ReserveSpeech(line, budget, characters))
        {
            Record($"本场流式配音额度：已预留 {characters}，累计 {budget.Used} / {budget.Limit} 估算计费字符。");
            return true;
        }
        Record("本场智能解说停止：剩余额度不足或本次进场已结束。");
        return false;
    }

    [HideFromIl2Cpp]
    private bool CanPrepareTacticalLine(LiveLine line) => CanUseTacticalText(line) &&
        tacticalBudget?.CanFit(DoubaoSpeechClient.EstimateBillableCharacters(line.Text)) == true;

    [HideFromIl2Cpp]
    private void StopTacticalIfUnaffordable(LiveLine line)
    {
        if (CanUseTacticalText(line))
            tacticalBudget?.StopIfUnaffordable(DoubaoSpeechClient.EstimateBillableCharacters(line.Text));
    }

    [HideFromIl2Cpp]
    private bool CanUseTacticalText(LiveLine line) =>
        DoubaoSpeechClient.EstimateBillableCharacters(line.Text) <= configuration.TacticalAnalysisMaxCharacters &&
        CanUseLiveSentence(line) && tacticalPreparation.CanDispatch(line.Speech) &&
        !recentCommentary.WouldRepeat(line.Speech, Time.unscaledTime);

    [HideFromIl2Cpp]
    private bool CanUseLiveSentence(LiveLine line) =>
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

    private void ObserveRepetitionVoice()
    {
        var voice = voiceLock.ActiveVoiceKey ??
            (requestedVoiceSignature == null ? null : BaseVoiceCache.VoiceKey(requestedVoiceSignature));
        if (pendingHistoryVoice == voice && (repetitionVoice == voice || Time.unscaledTime < nextHistoryRead))
            return;
        var changed = pendingHistoryVoice != voice;
        var resumeHistory = !changed;
        if (changed)
        {
            if (pendingHistoryVoice != null && repetitionVoice == null)
            {
                repetition.BeginMatch();
                unreadVoiceHistories[pendingHistoryVoice] = repetition;
            }
            PlaybackRepetition pending = null;
            resumeHistory = voice != null && unreadVoiceHistories.Remove(voice, out pending);
            repetition = pending ?? new PlaybackRepetition();
            repetition.CrossMatchWindow = configuration?.CrossMatchWindow ?? PluginConfiguration.DefaultCrossMatchWindow;
            repetition.MinimumShare = configuration?.CrossMatchRepeatRatio ?? 1;
            sentenceAliasCatalog = null;
        }
        pendingHistoryVoice = voice;
        RepetitionState history = null;
        var ready = voice != null && pendingHistoryWrites.TryGetValue(voice, out history) ||
            repetitionStore.TryRead(voice, out history);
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
        ResetAdaptiveBatch();
        repetition.Restore(history, preserveCurrent: resumeHistory);
        if (ready && resumeHistory)
            SaveRepetition();
        repeatBacklog.Replace(null, Array.Empty<RepetitionPlanItem>());
    }

    private void SaveRepetition()
    {
        if (repetitionVoice is not { } identity)
            return;
        WriteHistory(identity, repetition.Export());
    }

    private void RetryHistoryWrites()
    {
        foreach (var (identity, history) in pendingHistoryWrites.ToArray())
            WriteHistory(identity, history);
    }

    private void WriteHistory(string identity, RepetitionState history)
    {
        try
        {
            repetitionStore.Write(identity, history);
            pendingHistoryWrites.Remove(identity);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!pendingHistoryWrites.ContainsKey(identity))
                Record("本次未能保存解说统计，稍后重试。");
            pendingHistoryWrites[identity] = history;
            nextHistoryWrite = Time.unscaledTime + 2;
        }
    }

    [HideFromIl2Cpp]
    private void EnterOpeningStage(MatchPlaybackController controller, OpeningStage stage)
    {
        if (savedCareer.Pending) return;
        var id = controller?.Setup?.UniqueIds.matchUniqueId ?? 0;
        if (id <= 0)
        {
            DisableOpening();
            return;
        }
        if (!openingStages.Enter(id, stage, controller.Pointer)) return;
        Record($"游戏开场阶段：场次 {id}，{stage}。");
        nextPoll = 0;
        if (stage != OpeningStage.Live) return;
        var currentId = ReadFixtureId(out var active);
        if (currentId <= 0)
        {
            if (liveSpeech?.Cue.IsPrematch == true || tacticalPreparation.IsWriting) DisableOpening();
            return;
        }
        if (currentId != id || active?.Pointer != controller.Pointer) return;
        CancelUnheardIntroduction();
    }

    [HideFromIl2Cpp]
    private void DisableOpening()
    {
        openingStages.Disable();
        CancelUnheardIntroduction();
        Record("未能确认开场阶段，本次不再播赛前介绍。");
    }

    [HideFromIl2Cpp]
    private void CancelUnheardIntroduction()
    {
        tacticalPreparation.CancelIntroduction();
        if (liveSpeech is not { Cue.IsPrematch: true } audio) return;
        if (audio.Started) ObserveAudiblePlayback(Time.unscaledTime);
        if (!audio.Audible)
            SkipLiveSpeech("正式开赛前介绍尚未出声");
    }

    [HideFromIl2Cpp]
    private (int Home, int Away)? ReadAggregateScore(float now, string competition, (int Home, int Away) leg, bool requireCurrent = false)
    {
        if (!requireCurrent && (now < nextAggregateScan || (lastLiveClock > 60 && !aggregateScore.HasValue &&
            !competition.Contains("Cup", StringComparison.OrdinalIgnoreCase) && !competition.Contains("Knockout", StringComparison.OrdinalIgnoreCase) &&
            !competition.Contains("Europa", StringComparison.OrdinalIgnoreCase) && !competition.Contains("Champions", StringComparison.OrdinalIgnoreCase))))
            return aggregateScore?.For(leg);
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
                    var next = new AggregateReading(leg, (home.Value, away.Value));
                    if (home < leg.Home || away < leg.Away || aggregateScore is { } previous && !previous.AgreesWith(next)) continue;
                    aggregateScore = next;
                    return next.Total;
                }
            }
        }
        catch (Exception)
        {
            nextAggregateScan = now + 5f;
        }
        return requireCurrent ? null : aggregateScore?.For(leg);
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
    private (int Clock, int Home, int Away)? ReadFinalScore()
    {
        try
        {
            if (!AtFullTime() || matchView.m_matchUIState?.m_showReplayBanner?.Value != false ||
                matchView.m_matchInfo is not { } info || info.CurrentTimeSlice?.Value is not int clock ||
                info.HomeGoals?.Value is not int home || info.AwayGoals?.Value is not int away) return null;
            return (clock, home, away);
        }
        catch (Exception) { return null; }
    }

    [HideFromIl2Cpp]
    private bool AtFullTime()
    {
        try { return matchView.m_matchUIState?.m_matchStatePeriod?.Value == SI.Match.MatchPeriod.FullTime; }
        catch (Exception) { return false; }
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
    private static (long Match, int Season, long Competition)? ReadMatchIdentity(MatchPlaybackController controller)
    {
        try
        {
            var setup = controller?.Setup;
            if (setup == null || setup.UniqueIds.matchUniqueId <= 0)
                return null;
            return (setup.UniqueIds.matchUniqueId, setup.MatchInfo.competitionYear, setup.UniqueIds.parentCompUniqueId);
        }
        catch (Exception) { return null; }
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
        commentary.ClearRecentForm();
        repeatPlanningStop?.Cancel();
        ResetAdaptiveBatch();
        repeatBacklog.Replace(null, Array.Empty<RepetitionPlanItem>());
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
        speaker.volume = Mathf.Clamp01(1f - ((now - fadeStarted) / PlaybackTimeline.FadeSeconds));
        if (now - fadeStarted >= PlaybackTimeline.FadeSeconds)
            StopPlayback(now, PlaybackTimeline.FadeOutcome);
    }

    [HideFromIl2Cpp]
    private void AdvanceLiveSpeech(float now, double? followUpDeadline = null)
    {
        var audio = liveSpeech;
        if (audio.Started)
        {
            if (audio.Response.IsFaulted || audio.Response.IsCanceled || speaker == null || !speaker.isPlaying)
                EndLiveSpeech(PlaybackTimeline.VoiceStoppedOutcome);
            else if (audio.HasPlayedAll(speaker.timeSamples))
                EndLiveSpeech("播完");
            return;
        }

        if (audio.Response.IsFaulted || audio.Response.IsCanceled)
        {
            SkipLiveSpeech(LiveSpeechRejection(LiveSpeechReadiness.Unavailable));
            return;
        }

        if (audio.Cue.IsPrematch)
        {
            if (!OpeningStages.AllowsSpeech(openingStages.For(ReadFixtureId(out var active), active?.Pointer ?? IntPtr.Zero)))
            {
                SkipLiveSpeech("未处于赛前介绍阶段");
                return;
            }
            var verified = PrepareMatchNames(now, beforeStart: true, force: true);
            if (liveSpeech != audio) return;
            if (!verified || !MatchPlayer.ConfirmedLineup(roster))
            {
                SkipLiveSpeech("赛前名单无法复核");
                return;
            }
        }
        audio.SkipLeadingSilence();
        ReportSpeechReady(audio, now);
        StartReadyLiveSpeech(audio, now, followUpDeadline);
    }

    [HideFromIl2Cpp]
    private void ReportSpeechReady(LiveSpeechAudio audio, float now)
    {
        if (audio.ReadinessReported || !audio.Ready)
            return;
        audio.ReadinessReported = true;
        NotePlayback(audio.Cue, now, "声音就绪", FormattableString.Invariant($"台词 {audio.Line.Id}，首段有声 {audio.FirstSoundMs:F0} 毫秒"));
    }

    [HideFromIl2Cpp]
    private static string LiveSpeechRejection(LiveSpeechReadiness readiness) => readiness switch
    {
        LiveSpeechReadiness.Expired => "待播已过期",
        LiveSpeechReadiness.Repeated => "相邻同句已拦截",
        _ => "未开播，跳过本句智能解说",
    };

    [HideFromIl2Cpp]
    private void StartReadyLiveSpeech(LiveSpeechAudio audio, float now, double? followUpDeadline)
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
            SkipLiveSpeech("游戏未能创建流式声音");
            return;
        }
        livePcmReader = read;
        NotePlayback(audio.Cue, now, "交给播放器", $"台词 {audio.Line.Id}，请求 {audio.Dispatched?.RequestId}");
        audio.Started = StartPlayback(clip, now, followUpDeadline);
        if (!audio.Started)
        {
            SkipLiveSpeech(followUpDeadline.HasValue && Time.realtimeSinceStartupAsDouble > followUpDeadline.Value
                ? "超过接话窗口" : "游戏未能开播");
            return;
        }
        if (audio.Cue.IsPrematch) return;
        RegisterLivePlayback(audio, now);
    }

    [HideFromIl2Cpp]
    private void RegisterLivePlayback(LiveSpeechAudio audio, float now)
    {
        tactics.MarkSpoken(audio.Line);
        repetition.Played("live/tactics", audio.Line.Id, audio.Line.Speech);
        CommitStartedPlayback(audio.Cue, audio.Line.Speech, now, true);
        audibleSample = audio.LeadingSoundSample;
        NotePlayback(audio.Cue, now, "流式开播", FormattableString.Invariant($"台词 {audio.Line.Id}，入队后 {now - audio.Cue.QueuedAt:F3} 秒，首段有声 {audio.FirstSoundMs:F0} 毫秒，请求 {audio.Dispatched?.RequestId}"));
    }

    [HideFromIl2Cpp]
    private void SkipLiveSpeech(string reason)
    {
        EndLiveSpeech(reason);
        commentary.MarkPlaybackFailed(speaker != null && speaker.isPlaying);
    }

    [HideFromIl2Cpp]
    private void EndLiveSpeech(string reason)
    {
        if (liveSpeech == null)
            return;
        var audio = tacticalPreparation.DetachSpeech();
        ReportSpeechReady(audio, Time.unscaledTime);
        var playerPosition = audio.Started && speaker != null ? speaker.timeSamples : 0;
        reason = audio.Started ? audio.EndReason(playerPosition, reason) : audio.DiagnosticCancellation ?? reason;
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
        var now = Time.unscaledTime;
        playbackLog.EnqueueEvidence(audio.Cue.DiagnosticMatch ?? playbackTimeline.Match, now, "voice-result", new
        {
            cue = audio.Cue.DiagnosticId, started = audio.Started, reason, response,
            stoppedBeforeSound = !tacticalPreparation.Enabled && audio.Started && !audio.Audible,
            playerSample = playerPosition, samples = counts.ReceivedSamples,
            firstSoundMs = audio.FirstSoundMs, firstPlayableSample = audio.LeadingSoundSample,
            playableSeconds = audio.PlayableSeconds, sampleRate,
        });
        if (audio.Started && speaker != null)
            StopPlayback(now, reason);
        audio.Dispose();
        livePcmReader = null;
        var firstGap = counts.FirstGap is int first
            ? FormattableString.Invariant($"，首处在 {first / sampleRate:F3} 秒") : "";
        var tailLabel = responseStatus == TaskStatus.RanToCompletion ? "末段填静音" : "结束前未确认的静音";
        NotePlayback(audio.Cue, null, "流式结束", FormattableString.Invariant(
            $"台词 {audio.Line.Id}，{reason}，已开播 {audio.Started}，播放 {playerPosition / sampleRate:F2} 秒，收到 {counts.ReceivedSamples} 个采样，句中补静音 {counts.GapCount} 段共 {counts.GapSamples * 1000 / sampleRate:F0} 毫秒，最长 {counts.LongestGap * 1000 / sampleRate:F0} 毫秒{firstGap}，{tailLabel} {counts.TailSamples * 1000 / sampleRate:F0} 毫秒，服务响应 {response}，请求 {audio.Dispatched?.RequestId}"));
        if (!audio.Started)
            NotePlayback(audio.Cue, null, "取消", $"{reason}，首段有声 {(audio.FirstSoundMs is double firstSound ? $"{firstSound:F0} 毫秒" : "未收到")}");
    }

    [HideFromIl2Cpp]
    private void SaveLiveSpeechTrace(LiveSpeechAudio audio, int playerPosition, string reason, TaskStatus responseStatus)
    {
        var trace = audio.Capture(playerPosition);
        if (trace == null)
            return;
        var slot = $"tactics-{++tacticalTraceCount}";
        var path = Path.Combine(Path.GetDirectoryName(configPath), "stream-traces", slot);
        _ = Task.Run(() =>
        {
            try
            {
                trace.Write(path, audio.Line, audio.Cue.Clock, reason, responseStatus);
                Record($"已保存流式对照：{slot}，{audio.Line.Id}，{audio.Cue.Clock}");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Record($"流式对照保存失败：{slot}，{error.GetType().Name}");
            }
        });
    }

    private void Fade(float now)
    {
        fadeStarted = now;
        Record("离开当前播放时机，开始淡出。");
        if (playbackTimeline.Current != null)
            NotePlayback(playbackTimeline.Current, now, "淡出", "离开当前播放时机");
    }

    [HideFromIl2Cpp]
    private bool Play(CommentaryCue cue, RecordingCatalog activeRecordings, float now, MatchMode mode)
    {
        var recordRepetition = mode != MatchMode.Replay || !commentary.HasFinished;
        RefreshSentenceAliases(activeRecordings);
        PromptSettings settings = null;
        Recording candidate = null;
        double? decisionAt = null;
        Func<RecordingSelection, CalloutDecision> decide = null;
        if (cue.Actor != null && mode != MatchMode.Replay && usageLedger.MatchForFixture(voiceLock.MatchId) is Guid owner)
        {
            settings = adaptiveWriter.Prompts.Read();
            decisionAt = Time.realtimeSinceStartupAsDouble;
            var voice = ReadTacticalVoice();
            decide = body => calloutPolicy.Choose(owner, cue, body, roster,
                player => candidate = playerCallouts.Ready(player, owner, voice),
                settings.球员点名, decisionAt.Value);
        }
        CalloutRole? eligibleRole = null;
        bool Prefer(RecordingSelection body)
        {
            if (body.Subject is not { } role || decide(body).Name == null) return false;
            eligibleRole = role;
            return true;
        }
        var selection = repetition.Reserve(recentCommentary, activeRecordings, cue, now,
            configuration.SentencePlaysPerMatch, out var rejected, out var shortagePosition,
            decide == null ? null : Prefer, cue.Actor == null ? null : voiceLock.ForMatch(requestedVoiceSignature),
            mode == MatchMode.Replay);
        if (mode != MatchMode.Replay && cue.Actor != null && voiceLock.ActiveVoiceKey is { } key &&
            (key != repairedMatchVoiceKey || !repairedMatchPositions.Contains(MissingAudio.Position(cue))) &&
            missingAudio.RecordCallout(key, cue, voiceLock.ForMatch(requestedVoiceSignature),
                usageLedger.MatchForFixture(voiceLock.MatchId), diagnostics, now, selection, shortagePosition))
            Record($"已登记点名正文补录：{cue.Scene}，{MissingAudio.Position(cue)}");
        if (shortagePosition != null)
        {
            SaveRepetition();
            diagnostics?.InventoryJob(now, shortagePosition, false, "登记");
            Record($"逐句库存不足：{shortagePosition}，本场每句已播 {configuration.SentencePlaysPerMatch} 遍，登记补录。");
        }
        if (rejected != null)
        {
            if (selection == null && mode != MatchMode.Replay && MatchCommentary.IsShotOutcome(cue.Scene))
            {
                if (cue.PlaybackDelay == 0)
                    NotePlayback(cue, now, "延后", $"等待上一句与间隔，录音 {rejected.Clip.Name}");
                commentary.DeferPlayback(cue, Math.Max(recentCommentary.RepeatUntil ?? nextPoll, nextPoll));
                return false;
            }
            var gap = recentCommentary.EndedAt is double ended
                ? FormattableString.Invariant($"间隔 {now - ended:F3} 秒")
                : "同句仍在播";
            var action = selection == null ? "跳过，无替代" : "改播 " + selection.Clip.Name;
            NotePlayback(cue, now, "相邻同句已拦截", $"录音 {rejected.Clip.Name}，{gap}，{action}");
        }
        if (selection == null)
        {
            NotePlayback(cue, now, "未播放", rejected != null ? "相邻同句拦截，无替代录音" : "未找到可用录音");
            return false;
        }
        diagnostics?.BodyUsage(now, cue.DiagnosticId, "选中", selection, repetition);
        var recording = selection.Clip;

        var name = recording.Name;
        candidate = null;
        var decision = decide?.Invoke(selection) ?? new CalloutDecision(default, cue.Actor, null, "非点名事件或未确认场次");
        var playback = new FixedPlayback(selection, decision);
        var clip = PrepareClip(playback.Audio, out var error);
        if (clip == null && playback.NameSample.HasValue)
        {
            playback = new FixedPlayback(selection, decision with { Name = null, Reason = error });
            clip = PrepareClip(playback.Audio, out error);
        }
        if (mode != MatchMode.Replay)
            diagnostics?.Decision(now, cue, playback.Decision, selection, roster, settings, decisionAt,
                decision.Name != null && playback.Decision.Name == null ? null : candidate?.Text, eligibleRole);
        if (clip == null)
        {
            NoteRecordingPlayback(cue, now, "开播失败", error, selection);
            commentary.RetryFailedRecording(cue, name, activeRecordings, now);
            return false;
        }

        AudioClip PrepareClip(WavePcm decoded, out string failure)
        {
            var candidate = AudioClip.Create(name, decoded.Samples.Length / decoded.Channels,
                decoded.Channels, decoded.SampleRate, stream: false);
            failure = candidate == null ? "无法创建录音" : "无法写入录音数据";
            if (candidate == null || candidate.SetData(decoded.Samples, 0))
                return candidate;
            Destroy(candidate);
            return null;
        }

        NoteRecordingPlayback(cue, now, "交给播放器", "尝试播放", selection);
        if (StartPlayback(clip, now, replacement: cue))
        {
            playback.Started(AudioSettings.dspTime);
            playingFixed = playback;
            onBodyHeard = () =>
            {
                activeRecordings.MarkPlayed(selection);
                recentCommentary.MarkStarted(selection, playback.Text);
                if (recordRepetition)
                {
                    if (repetition.SentenceCount(selection.Speech) >= configuration.SentencePlaysPerMatch)
                        repetition.RegisterUnserved(cue, selection.Position, activeRecordings.SentenceKeys(selection.Position), selection.Scene);
                    repetition.Played(selection, selection.Scene ?? cue.Scene);
                    diagnostics?.BodyUsage(Time.unscaledTime, cue.DiagnosticId, "正文开播", selection, repetition);
                    SaveRepetition();
                }
                if (mode != MatchMode.Replay)
                    tactics.MarkFixedSpoken(cue, playback.Text);
            };
            CommitStartedPlayback(cue, selection.Speech, now, recordRepetition, selection);
            tacticalPreparation.RememberHighlightText(cue, playback.Text);
            Record($"已开播：{name}，{cue.Scene}，{cue.Source}，{cue.Clock}");
            if (selection.Scene is { } recordingScene && recordingScene != cue.Scene)
                Record($"实播录音用途：{recordingScene}，{selection.Position}，{cue.Clock}");
            return true;
        }
        NoteRecordingPlayback(cue, now, "开播失败", "播放器未启动", selection, startingPlayer: true);
        commentary.RetryFailedRecording(cue, name, activeRecordings, now);
        return false;
    }

    [HideFromIl2Cpp]
    private bool StartPlayback(AudioClip clip, float now, double? followUpDeadline = null, CommentaryCue replacement = null)
    {
        bool MissedDeadline() => followUpDeadline is double deadline && Time.realtimeSinceStartupAsDouble > deadline;
        if (MissedDeadline())
        {
            Destroy(clip);
            return false;
        }

        var previous = speaker;
        var interrupted = replacement != null && previous != null && previous.isPlaying ? playbackTimeline.Current : null;
        var candidate = interrupted == null ? previous : null;
        if (candidate == null)
        {
            candidate = gameObject.AddComponent<AudioSource>();
            if (candidate == null)
            {
                Destroy(clip);
                return false;
            }
            candidate.playOnAwake = false;
            candidate.spatialBlend = 0f;
        }

        if (interrupted == null)
            EndBeforePlayback(now, PlaybackTimeline.InterruptedOutcome);
        candidate.clip = clip;
        // Confirm that the new source can start without cutting the old source or overlapping its sound.
        candidate.volume = interrupted == null ? 1f : 0f;
        if (!MissedDeadline())
            candidate.Play();
        if (!candidate.isPlaying)
        {
            candidate.clip = null;
            Destroy(clip);
            if (candidate != previous)
                Destroy(candidate);
            return false;
        }

        if (interrupted != null)
        {
            var reason = PlaybackTimeline.InterruptedOutcome;
            if (liveSpeech is { Started: true } speech && speech.HasPlayedAll(previous.timeSamples))
                reason = "播完";
            else
            {
                RecordCueEvidence(interrupted, now, "接管", "改播候选", replacement: replacement);
                NotePlayback(interrupted, now, "被接管", replacement.DiagnosticReference);
                Record($"打断：{playingClip?.name}，改播 {clip.name}");
                reason = PlaybackTimeline.TakeoverOutcome(replacement);
            }
            EndBeforePlayback(now, reason);
            Destroy(previous);
            candidate.volume = 1f;
        }
        speaker = candidate;
        playingClip = clip;
        return true;
    }

    [HideFromIl2Cpp]
    private void EndBeforePlayback(float now, string reason)
    {
        if (liveSpeech is { Started: true })
            EndLiveSpeech(reason);
        else
            StopPlayback(now, reason);
    }

    [HideFromIl2Cpp]
    private void StopPlayback(float now, string outcome = PlaybackTimeline.InterruptedOutcome)
    {
        tacticalPreparation.EndOriginal(playbackTimeline.Current, now, natural: false);
        ObserveAudiblePlayback(now);
        RecordPlaybackEnd(now, outcome);
        if (speaker != null && playingClip != null)
        {
            speaker.Stop();
            recentCommentary.MarkEnded(now);
            speaker.clip = null;
        }
        if (playingClip != null)
            Destroy(playingClip);
        playingClip = null;
        playingFixed = null;
        onBodyHeard = null;
        fadeStarted = -1f;
    }

    [HideFromIl2Cpp]
    private void CommitStartedPlayback(CommentaryCue cue, SpokenLine speech, float now, bool statisticsChanged,
        RecordingSelection recording = null)
    {
        var frame = diagnosticFrame;
        var context = frame == null ? "当前画面未取得" :
            $"当前比赛时刻 {frame.Clock}，模式 {frame.Mode}，快进 {frame.FastForwarding}，{commentary.HighlightForDiagnostics}";
        var sentence = PlaybackTimeline.SentenceFingerprint(cue.LiveLine?.Text, speech);
        var group = MatchCommentary.RoutinePlaybackGroup(cue);
        var started = playbackTimeline.Begin(cue, now, DateTimeOffset.UtcNow, group,
            $"{context}，台词指纹 {sentence}，录音 {recording?.Clip.Name ?? "实时配音"}", playingFixed?.Text);
        playbackLog.EnqueueMatchText(cue.DiagnosticMatch ?? playbackTimeline.Match, started);
        RecordCueEvidence(cue, now, "开播", group, recording, counted: statisticsChanged);
        if (recording != null)
            CaptureFixedAudio(cue, now, playingFixed);
        audibleSample = playingFixed?.NameSample ?? playingFixed?.BodySample;
        audioBeforeSound = now;
        if (recording == null)
            recentCommentary.MarkStarted(speech);
        commentary.MarkPlaybackStarted(cue, now, recording);
        if (recording == null && statisticsChanged)
            SaveRepetition();
    }

    [HideFromIl2Cpp]
    private BackgroundScope CreateBackgroundScope()
    {
        var fixtureId = ReadFixtureId(out _);
        var history = matchFacts.History(matchDate.Date, roster, earlyStats);
        return BackgroundScope.FromGame(fixtureText, matchDate.Date, roster, history, ReadLeagueFixture()) with
        {
            Career = backgroundSession + "/" + savedCareer.Generation,
            FixtureId = fixtureId,
            WaitingForRoster = fixtureId <= 0 || roster.Length == 0 || history == null,
            UsageMatchId = usageLedger.MatchForFixture(fixtureId),
        };
    }

    [HideFromIl2Cpp]
    private static SI.Bindable.Bindings WorldBindings()
    {
        var sources = Resources.FindObjectsOfTypeAll<global::GameWorldTabsAndBookmarksModule>()
            .Where(module => module != null && module.m_bindings != null)
            .Select(module => module.m_bindings).DistinctBy(binding => binding.Pointer).Take(2).ToArray();
        return sources.Length == 1 ? sources[0] : null;
    }

    [HideFromIl2Cpp]
    private void ClearUpcoming()
    {
        upcoming.Reset();
        earlyStats = null;
        lastUpcomingReport = null;
    }

    [HideFromIl2Cpp]
    private void ObserveUpcoming(float now)
    {
        nextUpcoming = now + 0.5f;
        try
        {
            var bindings = WorldBindings();
            if (bindings == null)
            {
                ReportUpcoming("提交前球员资料：未找到唯一的游戏读取来源。");
                return;
            }
            upcoming.ObserveUpcoming(bindings, this);
            var data = upcoming.Snapshot();
            earlyStats = data.Fixture.Valid ? data : null;
            var report = $"提交前球员资料：{data.Fixture}，{upcoming.Counts(data)}。";
            ReportUpcoming(report);
        }
        catch (Exception e)
        {
            upcoming.Reset();
            earlyStats = null;
            nextUpcoming = now + 5;
            ReportUpcoming($"提交前球员资料读取失败：{e.GetType().Name}。");
        }
    }

    [HideFromIl2Cpp]
    private void ReportUpcoming(string report)
    {
        if (report != lastUpcomingReport) Record(report);
        lastUpcomingReport = report;
    }

    [HideFromIl2Cpp]
    private object DescribePrematch()
    {
        var data = matchFacts.Snapshot(matchDate.Date);
        var season = data.Select(roster, earlyStats);
        var reason = earlyStats == null ? "没有提前取得资料" :
            earlyStats.Fixture != data.Fixture ? "场次不符，忽略提前资料" : "已核对提前资料";
        Record($"赛前写词：{matchFacts.Counts(data)}，{reason}，按双方及最终名单匹配并提交 {season.Length}/{roster.Length} 人。");
        return matchFacts.Describe(matchDate.Date, season, savedCareer.Data?.Meetings(data.Fixture));
    }

    [HideFromIl2Cpp]
    private void ObserveMatchContext(MatchPlaybackController matchController, float now)
    {
        if (savedCareer.Pending || now < nextMatchContextRead)
            return;
        nextMatchContextRead = now + 1f;
        try
        {
            SI.Bindable.Bindings bindings = tacticalStatisticsReader.CacheFor(matchController)?.m_bindings;
            if (bindings == null && ReadGameState() is GameState.GameWorld or GameState.Match)
            {
                bindings = WorldBindings();
            }
            matchDate.Observe(bindings, this);
        }
        catch (Exception) { matchDate.Reset(); }

        try
        {
            var id = ReadFixtureId(out _);
            if (id > 0 && matchController != null)
            {
                matchFacts.Observe(matchController, id, this);
                if (observingLoads && matchFacts.Names is { } names && matchFacts.Key(matchDate.Date) is { Valid: true } key &&
                    ReadMatchIdentity(matchController) is { Season: > 0 } identity && identity.Match == id &&
                    MatchPlayer.ConfirmedLineup(roster))
                {
                    if (savedCareer.Data == null)
                    {
                        savedCareer.Data = new GameDataLibrary(gameDataFolder, Record);
                        Record("游戏未提供可核对的生涯和进度标识，仅复用本次载入以来核实的游戏资料。");
                    }
                    var rows = matchFacts.Snapshot(key.Date).Select(roster, earlyStats);
                    savedCareer.Data.Observe(new GameMatch(id, identity.Season, key, names), roster, rows);
                }
            }
            if (background == null) return;
            backgroundScope = CreateBackgroundScope();
            if (!backgroundScope.WaitingForRoster && backgroundWait.Wait(backgroundScope, now))
                backgroundScope = backgroundScope with { WaitingForRoster = true };
            if (tacticalPreparation.Enabled) background.Prepare(backgroundScope, configuration?.BackgroundSearch);
        }
        catch (Exception)
        {
            backgroundScope = null;
            background?.Prepare(null, configuration?.BackgroundSearch);
        }
    }

    // Keep only names read from the visible team sheet of this fixture in this save.
    private long namesFixture;
    private long namesGeneration;
    private Guid? namesMatch;
    private bool namesBeforeKickoff;
    private FixtureDisplayNames? verifiedNames;
    private float nextTeamSheetScan;

    [HideFromIl2Cpp]
    private void CaptureUsageTeams(long matchId, float now, bool beforeKickoff)
    {
        if (matchId <= 0 || savedCareer.Pending) return;
        var owner = usageLedger.MatchForFixture(matchId);
        if (namesFixture != matchId || namesGeneration != savedCareer.Generation || namesMatch.HasValue && namesMatch != owner ||
            beforeKickoff && !namesBeforeKickoff)
        {
            namesFixture = matchId;
            namesGeneration = savedCareer.Generation;
            verifiedNames = null;
            nextTeamSheetScan = 0;
        }
        namesBeforeKickoff = beforeKickoff;
        namesMatch = owner;
        if (string.IsNullOrWhiteSpace(verifiedNames?.Competition) && now >= nextTeamSheetScan)
        {
            nextTeamSheetScan = now + 1f;
            try
            {
                if (ReadFixtureNames(matchId) is { } names) verifiedNames = names;
            }
            catch (Exception) { /* The visible team sheet can be rebuilding. */ }
        }
        if (verifiedNames is { } sheet)
            usageLedger.ObserveTeams(matchId, sheet.Home, sheet.Away, beforeKickoff);
    }

    [HideFromIl2Cpp]
    private bool PrepareMatchNames(float now, bool beforeStart, bool force = false)
    {
        var scanned = false;
        try
        {
            var setup = matchView?.m_controller?.Setup;
            if (setup == null)
                return false;
            if ((force || now >= nextRosterScan) && setup.Entities is { } entities)
            {
                var players = new List<MatchPlayer>();
                for (var i = 0; i < entities.Length; i++)
                {
                    var entity = entities[i];
                    if (entity.kind != SI.Match.EntityKind.Player || entity.uniqueID <= 0 || entity.teamIndex is not (0 or 1))
                        continue;
                    players.Add(new MatchPlayer(entity.uniqueID, entity.teamIndex == 0 ? "Home" : "Away",
                        entity.billboardName, entity.shirtName)
                        { KnownRealPlayer = !entity.isRegenerated, Captain = entity.isCaptain, Starter = !entity.isWearingTracksuit });
                }
                var additions = players.Except(roster).ToArray();
                foreach (var player in additions)
                    Record($"球员姓名：{player.Side} {player.Id}，显示名「{player.DisplayName}」，球衣名「{player.ShirtName}」，播报名「{player.Name}」，来源：{player.NameSource}");
                if (beforeStart)
                {
                    if (MatchPlayer.ConfirmedLineup(roster) && !players.ToHashSet().SetEquals(roster))
                    {
                        DiscardUnplayedAnalysis();
                        tacticalPreparation.InvalidateIntroduction();
                    }
                    roster = players.ToArray();
                }
                else if (additions.Length > 0)
                    roster = MatchPlayer.UpdateRoster(roster, additions);
                scanned = true;
                nextRosterScan = now + 1f;
            }
            if (string.IsNullOrWhiteSpace(fixtureText?.Competition) && now >= nextFixtureNameScan)
            {
                nextFixtureNameScan = now + 1f;
                var fixture = ReadFixtureId(out _);
                var names = fixture > 0 && namesFixture == fixture && namesGeneration == savedCareer.Generation
                    ? verifiedNames : ReadFixtureNames(fixture);
                if (names.HasValue) fixtureText = names;
            }
        }
        catch (Exception)
        {
            // Game screens and match resources may not finish loading together.
        }
        return scanned;
    }

    [HideFromIl2Cpp]
    private FixtureDisplayNames? ReadFixtureNames(long fixtureId)
    {
        if (fixtureId <= 0 || ReadFixtureId(out _) != fixtureId) return null;
        FixtureDisplayNames? found = null;
        // Only inspect panels owned by the active match controller. Another game document can still show an old lineup.
        var header = matchView.m_matchHeader;
        if (header?.panel != null)
            found = FixtureDisplayNames.ReadHeader(key => FindMatchText(header, key));
        foreach (var root in new[] { matchView.m_matchOverviewRoot, matchView.m_backgroundRoot, matchView.m_fullscreenMatchSimulationRoot })
        {
            if (root?.panel != null && !ReadMatchNamePanels(root, ref found)) return null;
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
    private MatchPlayer? ReadPlayerName(MatchFrame frame, int index, MatchCommentaryEvent matchEvent,
        string code, string team, bool goal, string display, string substitutionText, out MatchPlayer[] incoming, out int playerId,
        out int[] substitutionIds, out int[] rulingPlayers)
    {
        rulingPlayers = null;
        substitutionIds = null;
        incoming = null;
        playerId = 0;
        var use = MatchPlayer.PlayerUseForEvent(code, goal);
        var substitution = MatchSignal.IsConfirmedSubstitution(code);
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
            if (TacticalCommentary.NeedsRulingPlayers(code))
                rulingPlayers = ids.ToArray().Take(2).ToArray();
            MatchPlayer? resolved;
            if (substitution)
            {
                substitutionIds = ids.ToArray();
                incoming = MatchPlayer.IncomingSubstitutes(team, ids, roster, substitutionText);
                var incomingPlayer = MatchPlayer.IncomingSubstitute(team, ids, roster, display);
                playerId = incomingPlayer?.Id ?? 0;
                return incomingPlayer;
            }
            // The fixed recording uses the event ID independently of existing tactical and repetition text.
            if (!scorer && !MatchSignal.IsLiveSave(code))
                playerId = MatchPlayer.EventPlayerId(team, ids, roster);
            if (!use.HasValue) return null;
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
                resolved = MatchPlayer.ResolveSave(team, ids, roster, display);
            }
            else
                resolved = MatchPlayer.Resolve(team, ids, roster,
                    requireSingleParticipant: code is MatchPlayer.InterceptionEvent or "EventPerfectSlideTackle");
            if (scorer || MatchSignal.IsLiveSave(code)) playerId = resolved?.Id ?? 0;
            return resolved;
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
            if (MatchPlayer.PlayerUseForEvent(code, goal: false) != PlayerNameUse.Attack)
            {
                // An intervening shot or save can change who actually scored.
                if (MatchPlayer.CanBreakScoringAttribution(code) ||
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
    private async Task<byte[]> SynthesizeChecked(ModelChoice profile, BaseVoiceLine line, CancellationToken token, SpeechPurpose purpose, Guid? matchId = null)
    {
        await CheckTranscriptReady(token).ConfigureAwait(false);
        return await speech.SynthesizeAsync(profile, line, token, purpose, matchId).ConfigureAwait(false);
    }

    [HideFromIl2Cpp]
    private void RegisterMissingRecording(CommentaryCue cue, bool fallback)
    {
        var voice = voiceLock.ActiveVoiceKey ??
            (requestedVoiceSignature == null ? null : BaseVoiceCache.VoiceKey(requestedVoiceSignature));
        if (voice == repairedMatchVoiceKey && repairedMatchPositions.Contains(MissingAudio.Position(cue)))
            return;
        if (missingAudio.Record(voice, cue, fallback, usageLedger.MatchForFixture(ReadFixtureId(out _)),
            diagnostics: diagnostics, now: Time.unscaledTime))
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
                line.Position ?? RecordingCatalog.DefaultPosition(line.Scene), recording);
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
            if (adaptiveIsRepeat && (canceled || failure != null || finishedAudio == null))
                adaptiveDiagnostics?.InventoryJob(now, adaptiveRequest.Position, adaptiveIsRotation, canceled ? "取消" : "失败",
                    failure: (failure as VoiceServiceException)?.Failure.ToString() ?? failure?.GetType().Name ?? "无可用录音");
            if (!adaptiveIsRepeat && (canceled || failure != null || finishedAudio == null))
                adaptiveDiagnostics?.Repair(now, adaptiveRequest.Position, canceled ? "取消" : "失败",
                    failure: (failure as VoiceServiceException)?.Failure.ToString() ?? failure?.GetType().Name ?? "无可用录音");
            var jobTrace = adaptiveDiagnostics;
            adaptiveDiagnostics = null;
            adaptiveJob = null;
            adaptiveJobStop?.Dispose();
            adaptiveJobStop = null;
            if (canceled)
                failure = null;
            if (failure is VoiceServiceException { Failure: VoiceServiceFailure.InvalidAudio } &&
                adaptiveConfigurationGeneration == configurationGeneration)
            {
                adaptiveAudioRejected.Add(adaptiveRequest.Position);
                adaptiveRetry.Reset();
                adaptiveDraft = null;
                adaptivePrepared = null;
                Record($"补录未通过录音检查，本次运行跳过：{adaptiveRequest.Position}");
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
                adaptiveStatus.Update(AdaptiveCapacityMessage, Record);
                return;
            }
            if (failure != null && adaptiveConfigurationGeneration == configurationGeneration)
            {
                var pauseReason = AdaptiveRetry.PauseReason(failure);
                if (pauseReason == null && failure is (InvalidDataException or JsonException) &&
                    (adaptiveDraft == null || finishedAudio != null || failure.Data["duplicateDraft"] is true))
                {
                    draftRetries.Result(adaptiveTask, now, 0, 1, jobTrace, adaptiveDraft?.WritingRequest ?? adaptiveWritingRequest, Record);
                    adaptiveRetry.Reset();
                    adaptiveDraft = null;
                    adaptivePrepared = null;
                    return;
                }
                if (adaptiveRetry.Failed(now) && pauseReason == null)
                    pauseReason = "补录多次失败，请检查服务后重新选择模型或重启游戏。";
                if (pauseReason != null)
                    adaptiveStatus.Pause(pauseReason, Record);
                else
                    adaptiveStatus.Update("通用补录暂未完成，原有录音继续使用。", Record);
            }
        }
        var textProfile = configuration?.SelectedTextModel;
        if (adaptiveStatus.Paused || !voiceGenerationEnabled || configuration?.Enabled != true || readingVoice != null ||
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
                (starterDrafts?.IsStarterPosition(position) != true || starterAudioReady.Contains(position)),
                entry => draftRetries.Allows(AdaptiveDraftTask.Missing(entry), now));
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
                    if (adaptiveBatch != null)
                        return;
                    var plan = adaptiveBatchDrafts.Plan(repeatBacklog.Pending(key).Where(CanPrepare), draftRetries, key, now);
                    if (plan.Sum(item => item.Count) > 1)
                    {
                        if (adaptiveBatchRetry.MayAttempt(now))
                            StartAdaptiveBatch(plan, signature, textProfile, now);
                        return;
                    }
                    repeating = repeatBacklog.Next(key, item => CanPrepare(item) &&
                        draftRetries.Allows(new(key, AdaptiveBatchTarget.From(item), true), now));
                }
            }
            if (!missing.HasValue && !repeating.HasValue)
                return;
            adaptiveRequest = missing ?? new MissingRecording(key, repeating.Value.Scene, repeating.Value.Position, 0);
            adaptiveIsRepeat = repeating.HasValue;
            adaptiveTask = repeating is { } item ? new(key, AdaptiveBatchTarget.From(item), true) :
                AdaptiveDraftTask.Missing(adaptiveRequest);
            adaptiveIsRotation = repeating?.Rotation == true;
            adaptiveRotationPlan = repeating.GetValueOrDefault();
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
        if (!adaptiveRetry.HasFailures)
        {
            adaptiveWritingRequest = null;
            adaptiveSingleDraft = false;
        }
        var writingLabel = adaptiveIsRepeat ? "补足批量尾项的单条写词" : "急用单条写词";
        adaptiveDraftKey = draftKey;
        var rotation = adaptiveIsRotation;
        var trace = adaptiveDiagnostics = adaptiveIsRepeat || request.MatchId.HasValue &&
            request.MatchId == usageLedger.MatchForFixture(voiceLock.MatchId) ? diagnostics : null;
        var original = adaptiveIsRepeat ? null : trace?.RepairCue(request.Position);
        if (!adaptiveIsRepeat) trace?.Repair(now, request.Position, "开始");
        else trace?.InventoryJob(now, request.Position, adaptiveIsRotation, "开始");
        adaptiveJob = Task.Run(async () =>
        {
            using var activity = trace?.Begin(now, original, position: request.Position);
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
                        {
                            baseVoiceCache.ReportDuplicate(candidate, "配音前发现与已有录音重复");
                            return (null, candidate, new InvalidDataException("配音前发现与已有录音重复。")
                                { Data = { ["duplicateDraft"] = true } });
                        }
                    }
                    else if (draft == null)
                    {
                        adaptiveSingleDraft = true;
                        draft = await AdaptiveRecordingRun.WriteAsync(baseVoiceCache, signature, request,
                            (item, _, token) => TraceWriting($"{writingLabel}（{item.Position}）", () =>
                                AdaptiveLineWriter.WriteAsync(adaptiveWriter, textProfile, item.Scene, item.Position, token, style,
                                    item.MatchId, rotation, id => adaptiveWritingRequest = id)),
                            cancellation, starterTexts, retired).ConfigureAwait(false);
                    }
                    else
                        baseVoiceCache.EnsureAdaptiveCapacity(signature, request.Position, retired);
                    prepared = await baseVoiceCache.PrepareAdaptiveAudio(draft.Value,
                        (line, token) => SynthesizeChecked(voiceProfile, line, token, SpeechPurpose.Adaptive, request.MatchId),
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
    private async Task<T> TraceWriting<T>(string label, Func<Task<T>> write, MatchDiagnostics trace = null, double now = 0)
    {
        using var activity = trace?.Begin(now);
        Record(FormattableString.Invariant($"{label}开始：{DateTimeOffset.UtcNow:O}"));
        try { return await write().ConfigureAwait(false); }
        catch (TextModelRejection rejection)
        {
            Record($"{label}失败：{TextFailureForDiagnostics(rejection)}");
            throw;
        }
        finally { Record(FormattableString.Invariant($"{label}结束：{DateTimeOffset.UtcNow:O}")); }
    }

    [HideFromIl2Cpp]
    private void ResetAdaptiveBatch()
    {
        adaptiveBatchStop?.Cancel();
        adaptiveBatchDrafts.Clear();
        adaptiveBatchRetry.Reset();
    }

    [HideFromIl2Cpp]
    private void StartAdaptiveBatch((AdaptiveBatchTarget Target, int Count)[] plan, string signature, ModelChoice writer, float now)
    {
        var trace = adaptiveBatchDiagnostics = diagnostics;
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
                        AdaptiveStarterTexts(target.Position), cancellation), Rotation: target.Rotation));
            }
            var requested = tasks.Sum(task => task.Count);
            if (requested < 2)
                return (blocked.ToArray(), Array.Empty<(AdaptiveBatchTarget, int, BaseVoiceLine[])>(), (Guid?)null);
            await CheckTranscriptReady(cancellation).ConfigureAwait(false);
            using var activity = trace?.Begin(now);
            BaseVoiceLine[][] lines;
            Guid? writingRequest = null;
            try
            {
                lines = await TraceWriting($"批量写词（{requested} 条）", () =>
                    AdaptiveLineWriter.WriteAsync(adaptiveWriter, writer, tasks, cancellation, style: style,
                        onRequest: id => writingRequest = id)).ConfigureAwait(false);
            }
            catch (Exception error) when (error is (InvalidDataException or JsonException) && AdaptiveRetry.PauseReason(error) == null)
            {
                lines = tasks.Select(_ => Array.Empty<BaseVoiceLine>()).ToArray();
            }
            return (blocked.ToArray(), available.Select((target, i) => (target, tasks[i].Count, lines[i])).ToArray(), writingRequest);
        }, cancellation);
    }

    [HideFromIl2Cpp]
    private void FinishAdaptiveBatch(float now)
    {
        if (adaptiveBatch?.IsCompleted != true)
            return;
        var work = adaptiveBatch;
        var trace = adaptiveBatchDiagnostics;
        adaptiveBatchDiagnostics = null;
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
            var (blocked, drafts, request) = work.Result;
            var writer = configuration?.SelectedTextModel;
            foreach (var target in blocked)
                adaptiveCapacity.Defer((requestedVoiceSignature, writer?.Endpoint, writer?.Model), target.Position, target.Retired, null);
            if (blocked.Length > 0)
            {
                adaptiveStatus.Update(AdaptiveCapacityMessage, Record);
            }
            var key = BaseVoiceCache.VoiceKey(requestedVoiceSignature);
            foreach (var (target, count, lines) in drafts)
                adaptiveBatchDrafts.Accept(key, target, count, lines, draftRetries, now, trace, request, Record);
            var requested = drafts.Sum(entry => entry.Count);
            var accepted = drafts.Sum(entry => entry.Lines.Length);
            if (requested > 0)
                Record($"批量写词已接收 {accepted}/{requested} 条，剩余缺项仍在补录计划中。");
            adaptiveBatchRetry.Reset();
            return;
        }
        if (AdaptiveRetry.PauseReason(work.Exception?.GetBaseException()) is { } reason)
        {
            adaptiveStatus.Pause(reason, Record);
            return;
        }
        if (adaptiveBatchRetry.Failed(now))
        {
            adaptiveStatus.Update("批量写词多次未完成，已有录音继续使用。重新载入设置后可重试。", Record);
        }
    }

    [HideFromIl2Cpp]
    private bool TryPublishAdaptive(PreparedAdaptiveAudio prepared)
    {
        // Apply the disk snapshot before a replacement, so a queued read cannot restore the retired clip.
        if (readingPreviousVoice != null || readingVoice != null && adaptiveVoiceSignature == requestedVoiceSignature)
            return false;
        var line = prepared.Line;
        if (adaptiveIsRotation && adaptiveRequest.VoiceKey == repetitionVoice && requestedVoiceLibrary != null &&
            repetition.RotationDelay(adaptiveRotationPlan, repetitionVoice, lastRepeatPlan.Gap,
                configuration.CrossMatchRotationGap, requestedVoiceLibrary, configuration.SentencePlaysPerMatch,
                missingAudio.PendingPositions(repetitionVoice)) is { } reason)
        {
            adaptiveCapacity.Complete(adaptiveJobProfile, line.Position, adaptiveRetired);
            adaptiveDiagnostics?.InventoryJob(Time.unscaledTime, line.Position, true, "暂缓", failure: reason);
            adaptiveRetry.Reset();
            adaptiveDraft = null;
            adaptivePrepared = null;
            return true;
        }
        if (adaptiveIsRotation && (adaptiveRequest.VoiceKey != repetitionVoice ||
            adaptiveStatisticsGeneration != repetitionGeneration || adaptiveVoiceSignature != requestedVoiceSignature ||
            line.Position != adaptiveRotationPlan.Position || line.Scene != adaptiveRotationPlan.Scene ||
            requestedVoiceLibrary?.CanReplace(adaptiveRotationPlan, line.Text) != true))
        {
            adaptiveCapacity.Complete(adaptiveJobProfile, line.Position, adaptiveRetired);
            throw new InvalidDataException("换新目标已变化或正文重复，保留原录音。");
        }
        if (adaptiveRetired != null && (commentary.HasQueuedRecording(line.Position, adaptiveRetired) ||
            (speaker != null && speaker.isPlaying && playingFixed?.Body.Clip.Name == adaptiveRetired &&
                string.Equals(playingFixed.Body.Position, line.Position, StringComparison.OrdinalIgnoreCase))))
            return false;
        using var activity = adaptiveDiagnostics?.Begin(Time.unscaledTime, position: line.Position);
        var recording = baseVoiceCache.TryCommitAdaptive(adaptiveVoiceSignature, prepared,
            adaptiveRetired, adaptiveStop.Token, adaptiveSupersededStarter);
        if (recording == null)
            return false;
        adaptiveCapacity.Complete(adaptiveJobProfile, line.Position, adaptiveRetired);
        if (adaptiveConfigurationGeneration == configurationGeneration)
        {
            if (adaptiveIsRepeat && adaptiveSingleDraft)
                draftRetries.Result(adaptiveTask, Time.unscaledTime, 1, 1, adaptiveDiagnostics, line.WritingRequest, Record);
            adaptiveStatus.Update(adaptiveCapacity.HasBlocked ? AdaptiveCapacityMessage : null);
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
            if (requestedVoiceLibrary != null)
                repetition.CurrentAdditionsNeeded(line.Position, requestedVoiceLibrary, configuration.SentencePlaysPerMatch);
            if (adaptiveIsRepeat)
                repeatBacklog.Complete(adaptiveRequest.VoiceKey, adaptiveRequest.Position);
            if (adaptiveIsRotation)
                repetition.MarkRotated(adaptiveRequest.VoiceKey, adaptiveRotationPlan, requestedVoiceLibrary);
            SaveRepetition();
        }
        if (adaptiveIsRepeat) adaptiveDiagnostics?.InventoryJob(Time.unscaledTime, line.Position, adaptiveIsRotation, "完成", recording);
        if (adaptiveIsRepeat)
            missingAudio.Complete(adaptiveRequest.VoiceKey, adaptiveRequest.Position, recording);
        else
        {
            var filled = draftRetries.FinishRepair(missingAudio, adaptiveRequest, recording, Time.unscaledTime,
                adaptiveDiagnostics, line.WritingRequest, Record);
            adaptiveDiagnostics?.Repair(Time.unscaledTime, adaptiveRequest.Position, filled ? "完成" : "失败", recording,
                filled ? null : "点名正文缺口仍存在");
            if (!filled) return true; // The worker is done, the gap is still pending.
        }
        Record($"{(adaptiveIsRotation ? "换新" : "补录")}已就绪：{line.Scene}，{line.Position}");
        return true;
    }

    [HideFromIl2Cpp]
    private bool UpdateRepeatPlan(string key)
    {
        var input = (key, repetition.Revision, Inventory: adaptiveInventoryRevision, configuration.SentencePlaysPerMatch,
            configuration.CrossMatchWindow, configuration.CrossMatchRepeatRatio, configuration.CrossMatchRotationGap,
            Missing: missingAudio.Revision);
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
                var (plan, reviews) = repeatPlanning.Result;
                if (lastRepeatPlan.Key != key || lastRotationMatch != diagnostics?.Match) lastRotationReviews.Clear();
                lastRotationMatch = diagnostics?.Match;
                foreach (var review in reviews)
                {
                    if (lastRotationReviews.Contains(review)) continue;
                    if (diagnostics != null) diagnostics.Add(Time.unscaledTime, "rotation", review);
                    else Record($"跨场换新：{review.Position}，{review.Line}，出现 {review.Matches}/{review.Window} 场，适用正文 {review.Applicable} 条，{review.Reason}。");
                }
                lastRotationReviews.Clear();
                lastRotationReviews.UnionWith(reviews);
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
        priorInventoryInput.Missing = lastRepeatPlan.Missing;
        var missing = missingAudio.PendingPositions(key);
        var pendingRotations = canRotate ? null : priorInventoryInput == lastRepeatPlan
            ? repeatBacklog.RotatePositions(key) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        repeatPlanInput = input;
        repeatPlanningStop = CancellationTokenSource.CreateLinkedTokenSource(adaptiveStop.Token);
        var cancellation = repeatPlanningStop.Token;
        repeatPlanning = Task.Run(() =>
        {
            var reviews = new List<RotationReview>();
            var plan = recorded.PlanCurrent(catalog, target).Where(item => !missing.Contains(item.Position))
                .Concat(catalog.SentenceRotations(recorded, target, share, reviews, pendingRotations, missing)).ToArray();
            return (plan, reviews);
        }, cancellation);
        return false;
    }

    [HideFromIl2Cpp]
    private static bool HasOpeningKickoff(MatchFrame frame)
    {
        var events = frame.CommentaryEvents;
        if (events == null) return false;
        var last = Math.Min(frame.CurrentLastEventIndex, events.Count - 1);
        for (int i = Math.Max(0, frame.CurrentFirstEventIndex); i <= last; i++)
        {
            var gameEvent = events[i];
            if (gameEvent != null && gameEvent.TimeSlice <= frame.CurrentTimeSlice &&
                MatchSignal.IsOpeningKickoff(gameEvent.CommentaryEventID.ToString(), gameEvent.TimeSlice)) return true;
        }
        return false;
    }

    [HideFromIl2Cpp]
    private MatchSignal[] ReadSignals(MatchFrame frame, MatchMode mode)
    {
        var terminalOnly = mode != MatchMode.Highlights;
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
            var eventId = matchEvent.CommentaryEventID;
            var code = eventId.ToString();
            var isGoal = mode != MatchMode.Replay && eventId.IsAnyTypeOfGoal();
            var boundaryGoal = mode == MatchMode.Idle && MatchCommentary.IsBoundaryGoalSignal(code, isGoal);
            if (!MatchSignal.ShouldRead(mode, code, matchEvent.TimeSlice, boundaryGoal))
                continue;
            var (display, substitutionText) = MatchSignal.NeedsDisplayText(code)
                ? ReadDisplayText(matchEvent, MatchSignal.NeedsSaveDescription(code), MatchSignal.IsConfirmedSubstitution(code)) : ("", "");
            var namedIncident = mode != MatchMode.Replay &&
                (MatchSignal.IsConfirmedSubstitution(code) || isGoal || MatchSignal.IsShootoutEvent(code));
            var team = terminalOnly && !boundaryGoal && !MatchSignal.IsShootoutEvent(code) && !namedIncident ? "" : matchEvent.Team.ToString();
            MatchPlayer[] incoming = null;
            int[] substitutionIds = null, rulingPlayers = null;
            var playerId = 0;
            var playerText = terminalOnly && !namedIncident ? null : ReadPlayerName(frame, index, matchEvent, code, team,
                isGoal, display, substitutionText, out incoming, out playerId, out substitutionIds, out rulingPlayers);
            signals.Add(new MatchSignal(index, matchEvent.TimeSlice, code, display, team,
                playerText: playerText?.Name, playerId: playerId, incomingPlayers: incoming,
                nativePenaltyContext: !terminalOnly && eventId.TakePenalty(),
                nativeSendingOff: !terminalOnly && eventId.IsSentOffEvent(),
                nativeFreeKickTaken: !terminalOnly && eventId.ShotFreeKick(),
                nativeCornerTaken: !terminalOnly && eventId.TakeCornerKick(),
                nativeAnyGoal: isGoal) { SubstitutionIds = substitutionIds, RulingPlayers = rulingPlayers });
        }
        return signals.ToArray();
    }

    [HideFromIl2Cpp]
    private static (string Display, string Substitution) ReadDisplayText(MatchCommentaryEvent matchEvent, bool includePast, bool substitution)
    {
        try
        {
            var (display, all) = MatchSignal.JoinDisplayParts(ReadDisplayParts(matchEvent.TextPresent, substitution));
            if (includePast) display += " " + string.Join(" ", ReadDisplayParts(matchEvent.TextPast));
            return (display, all);
        }
        catch (Exception)
        {
            return ("", "");
        }
    }

    [HideFromIl2Cpp]
    private static string[] ReadDisplayParts(Il2CppStringArray parts, bool allParts = false)
    {
        if (parts == null) return Array.Empty<string>();
        var text = new string[allParts ? parts.Length : Math.Min(parts.Length, 8)];
        var index = 0;
        try
        {
            for (; index < text.Length; index++) text[index] = parts[index];
        }
        catch (Exception) when (index >= 8)
        {
            Array.Resize(ref text, 8);
        }
        return text;
    }

    private void OnDestroy()
    {
        playerCallouts?.Reset();
        SettingsHotkey.Instance.Detach();
        OpeningStageObserver.Detach();
        SaveLoadObserver.Detach();
        ClearUpcoming();
        matchFacts.Reset();
        matchDate.Reset();
        savedCareer.Data?.Flush().Wait(TimeSpan.FromSeconds(1));
        background?.Dispose();
        if (pendingHistoryVoice != null && repetitionVoice == null)
            unreadVoiceHistories[pendingHistoryVoice] = repetition;
        foreach (var (voice, pending) in unreadVoiceHistories)
        {
            if (repetitionStore.TryRead(voice, out var previous))
            {
                pending.Restore(previous, preserveCurrent: true);
                WriteHistory(voice, pending.Export());
            }
        }
        RetryHistoryWrites();
        tacticalPreparation.CancelWriting("退出插件");
        EndLiveSpeech("退出插件");
        if (playingClip != null)
            StopPlayback(Time.unscaledTime, "退出插件");
        FinishReplayEvidence(Time.unscaledTime);
        FlushMatchFinishes();
        StopStarterWriting();
        rebuildStop?.Cancel();
        adaptiveStop.Cancel();
        if (!adaptiveIsRepeat) adaptiveDiagnostics?.Repair(Time.unscaledTime, adaptiveRequest.Position, "取消", failure: "退出插件");
        adaptiveDiagnostics = null;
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
        if (usageLedger != null)
        {
            var (saved, pending) = usageLedger.FlushOnExitAsync(TimeSpan.FromMilliseconds(250)).GetAwaiter().GetResult();
            if (!saved) Record("退出时部分用量未能保存，请检查磁盘空间和插件目录权限。");
            if (pending > 0) Record($"退出时仍有 {pending} 笔写词或背景搜索请求没有结束记录。");
        }
        if (playbackLog?.TryFlush(TimeSpan.FromMilliseconds(350), exiting: true) == false)
            warnPlaybackLog?.Invoke("游戏退出前未能写完诊断日志，最后几条记录可能缺失。");
    }

    [HideFromIl2Cpp]
    private void RecordGameVersion()
    {
        try
        {
            if (!StaticData.Exists())
                return;
            var version = StaticData.Instance.GameVersionAsset?.text?.Trim();
            if (string.IsNullOrWhiteSpace(version))
                return;
            reportedGameVersion = version;
            Record($"游戏版本：{version}");
        }
        catch (Exception error)
        {
            reportedGameVersion = "未取得";
            Record($"游戏版本未取得：{error.GetType().Name}");
        }
    }

    [HideFromIl2Cpp]
    private static string TextFailureForDiagnostics(Exception error) => error is TextModelRejection rejection
        ? $"服务拒绝（状态 {(int)rejection.StatusCode}）" : error.GetType().Name;

    [HideFromIl2Cpp]
    private void RecordFixture(long fixture)
    {
        var next = (Fixture: fixture, Names: fixtureText, Date: matchDate.Date);
        if (next == reportedFixture)
            return;
        reportedFixture = next;
        var fixtureLabel = fixture > 0 ? fixture.ToString(System.Globalization.CultureInfo.InvariantCulture) : "未取得";
        RecordMatch($"比赛资料：场次 {playbackTimeline.Match:N}，游戏场次 {fixtureLabel}，日期 {next.Date ?? "未取得"}，主队 {next.Names?.Home ?? "未取得"}，客队 {next.Names?.Away ?? "未取得"}，赛事 {next.Names?.Competition ?? "未取得"}");
    }

    [HideFromIl2Cpp]
    private void NotePlayback(CommentaryCue cue, double? time, string action, string detail)
    {
        var now = time ?? Time.unscaledTime;
        var line = playbackTimeline.Note(cue, now, DateTimeOffset.UtcNow, action, detail);
        if (action == "未播放" && cue.DiagnosticMatch == diagnostics?.Match)
            diagnostics?.Skipped(now, cue, roster, detail);
        playbackLog.EnqueueMatchText(cue.DiagnosticMatch ?? playbackTimeline.Match, line);
        RecordCueEvidence(cue, now, action, detail);
    }

    private void RecordMatch(string message) => playbackLog.EnqueueMatchText(playbackTimeline.Match, message);

    private void Record(string message) => playbackLog.Enqueue(message);
}
