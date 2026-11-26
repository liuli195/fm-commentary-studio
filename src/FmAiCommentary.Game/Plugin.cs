using System;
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
    private readonly SaveStatisticsSession statisticsSession = new();
    private RepetitionStore repetitionStore;
    private bool reportedStatisticsStateFailure;
    private readonly RepeatBacklog repeatBacklog = new();
    private Task<RepetitionPlanItem[]> repeatPlanning;
    private CancellationTokenSource repeatPlanningStop;
    private (string Key, long Revision, long Inventory, int Window, double Target, int CrossWindow, double Share, int Gap) repeatPlanInput;
    private (string Key, long Revision, long Inventory, int Window, double Target, int CrossWindow, double Share, int Gap) lastRepeatPlan;
    private long adaptiveInventoryRevision;
    private readonly CancellationTokenSource adaptiveStop = new();
    private TextModelClient adaptiveWriter;
    private Task<(PreparedAdaptiveAudio Audio, BaseVoiceLine? Draft, Exception Failure)> adaptiveJob;
    private CancellationTokenSource adaptiveJobStop;
    private (bool Enabled, string Voice, string VoiceCredential, string Endpoint, string Model, string TextCredential) adaptiveRequestSettings;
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
    private IReadOnlyList<BaseVoiceLine> baseVoiceLines;
    private string requestedVoiceSignature;
    private ModelChoice requestedVoiceChoice;
    private bool voiceGenerationEnabled;
    private HttpClient speechHttp;
    private DoubaoSpeechClient speech;
    private BaseVoiceRun readingVoice;
    private Task<(string Key, RecordingCatalog Catalog, bool StarterComplete)?> readingPreviousVoice;
    private RecordingCatalog requestedVoiceLibrary;
    private NameVoiceLibrary nameLibrary;
    private BaseVoiceRun readingNames;
    private readonly HashSet<BaseVoiceLine> requestedNames = new();
    private readonly List<BaseVoiceLine> pendingNames = new();
    private readonly Dictionary<(int Index, int Clock), string> reportedScorers = new();
    private bool numberFragmentsQueued;
    private MatchPlayer[] roster = Array.Empty<MatchPlayer>();
    private FixtureNameAudio fixtureNames;
    private string voiceMessage;
    private string adaptiveVoiceMessage;
    private bool adaptivePaused;
    private string nameVoiceMessage;
    private readonly HashSet<string> reportedSignals = new(StringComparer.Ordinal);
    private PlaybackLog playbackLog;
    private string configPath;
    private PluginConfiguration configuration;
    private string configMessage;
    private Label settingsNameStatus;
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
        try { SaveLoadObserver.Install(statisticsSession, Record); }
        catch (Exception) { Record("当前游戏版本无法确认读档来源，解说统计暂存于本次运行。"); }
        baseVoiceCache = new BaseVoiceCache(Path.Combine(directory, "voice-cache"));
        nameLibrary = new NameVoiceLibrary(Path.Combine(directory, "voice-cache"));
        baseVoiceLines = BaseVoiceCache.LoadPackagedLines();
        speechHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(25),
            MaxResponseContentBufferSize = 4 * 1024 * 1024,
        };
        speech = new DoubaoSpeechClient(speechHttp);
        adaptiveWriter = new TextModelClient(speechHttp);
        voiceLock = new MatchVoiceLock(recordings, baseVoiceCache.RememberLastVoice);
        readingPreviousVoice = Task.Run(() => baseVoiceCache.ReadLastVoice(baseVoiceLines));
        commentary = new MatchCommentary(
            (cue, reason) => Record($"未播放：{cue.Scene}，{cue.Source}，{cue.Clock}，{reason}"),
            reportMissing: cue =>
            {
                if (missingAudio.Record(voiceLock.ActiveVoiceKey, cue))
                    Record($"已登记待补录：{cue.Scene}，{cue.AudioPosition ?? RecordingCatalog.DefaultPosition(cue.Scene)}");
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
            var now = Time.unscaledTime;
            if (speaker != null && !speaker.isPlaying)
                recentCommentary.MarkEnded(now);
            try
            {
                UpdateSettingsPanel();
            }
            catch (Exception error)
            {
                CloseSettingsPanel();
                Record($"无法打开解说设置：{error.GetType().Name}，可再次按 F8 重试。");
            }
            PublishReadVoice();
            PublishNameVoice();
            UpdateAdaptiveVoice(now);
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
        adaptivePaused = false;
        adaptiveVoiceMessage = null;
        adaptiveRetry.Reset();
        adaptiveBatchRetry.Reset();
        var voice = configuration?.SelectedVoice;
        var writer = configuration?.SelectedTextModel;
        var requestSettings = (configuration?.Enabled == true, voice?.VoiceSignature, voice?.ApiKey,
            writer?.Endpoint, writer?.Model, writer?.ApiKey);
        if (adaptiveRequestSettings != requestSettings)
        {
            configurationGeneration++;
            adaptiveJobStop?.Cancel();
            repeatPlanningStop?.Cancel();
            ResetAdaptiveBatch();
            adaptiveDraft = null;
            adaptivePrepared = null;
        }
        if (repeatPlanningStop != null && (repeatPlanInput.Window != configuration?.RepeatWindowMatches ||
            repeatPlanInput.Target != configuration?.AverageRepeatsTarget ||
            repeatPlanInput.CrossWindow != configuration?.CrossMatchWindow ||
            repeatPlanInput.Share != configuration?.CrossMatchRepeatRatio ||
            repeatPlanInput.Gap != configuration?.CrossMatchRotationGap))
            repeatPlanningStop.Cancel();
        adaptiveRequestSettings = requestSettings;
        adaptiveCapacity.Reset(voice?.VoiceSignature, writer?.Endpoint, writer?.Model);
    }

    [HideFromIl2Cpp]
    private void ReadSelectedVoice(bool refresh = false)
    {
        ResetAdaptiveConfiguration();
        repetition.Window = configuration?.RepeatWindowMatches ?? 5;
        repetition.CrossMatchWindow = configuration?.CrossMatchWindow ?? 6;
        baseVoiceCache.SetGeneralCapacity((configuration?.VoiceLibraryCapacityMb ??
            PluginConfiguration.DefaultVoiceLibraryCapacityMb) * 1_000_000L);
        nameLibrary.Cache.SetNameCapacity((configuration?.NameLibraryCapacityMb ?? PluginConfiguration.DefaultNameLibraryCapacityMb) * 1_000_000L);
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
        ResetNamePreparation();
        roster = Array.Empty<MatchPlayer>();
        fixtureNames = null;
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
            generate ? (line, cancellation) => speech.SynthesizeAsync(choice, line.Text, cancellation, line.Direction, line.Delivery) : null,
            includeAdaptive: true);
    }

    [HideFromIl2Cpp]
    private void PublishReadVoice()
    {
        if (readingPreviousVoice?.IsCompleted == true)
        {
            var completedPrevious = readingPreviousVoice;
            readingPreviousVoice = null;
            if (completedPrevious.IsCompletedSuccessfully && completedPrevious.Result is { } previous)
            {
                voiceLock.RestoreFallback(previous.Key, previous.Catalog, complete: previous.StarterComplete);
                if (requestedVoiceSignature != null)
                    ReadFallbackParts(requestedNames);
            }
            else
                _ = completedPrevious.Exception;
        }
        if (readingVoice == null)
            return;
        var finished = readingVoice.Completion.IsCompleted;
        if (readingVoice.DrainInto(requestedVoiceLibrary, PublishToMatch) is { } progress)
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
                VoiceServiceFailure.Capacity => "通用语音库空间不足，已有打底仍可使用。",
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

        SetSettingsText(settingsVoiceStatus, adaptiveVoiceMessage ?? voiceMessage ?? $"已加载 {recordings.Count} 条本机测试录音");
        SetSettingsText(settingsNameStatus, nameVoiceMessage ?? "");
        settingsNameStatus.style.display = nameVoiceMessage == null ? DisplayStyle.None : DisplayStyle.Flex;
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
        settingsNameStatus = SettingsLabel("", 22);
        settingsNameStatus.style.display = DisplayStyle.None;
        settingsPanel.Add(settingsNameStatus);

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
                if (kind == ModelChoices.Voice)
                    ReadSelectedVoice();
                else
                    ResetAdaptiveConfiguration();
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
        nextPoll = now + 0.25f;
        ObserveStatisticsSave();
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
            lineupObject = null;
            nextLineupObjectScan = 0;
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
            var lineup = ReadLineup(now);
            if (lineup || matchId > 0)
            {
                if (voiceLock.ObserveMatch(matchId, startsAgain: lineup && commentary.IsNewLiveOpening(0, 0, 0, MatchMode.Idle)))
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
                    aggregate: ReadAggregateScore(now, competition), weather: ReadWeather(), names: fixtureNames), now);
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
        var atLineup = frame.CurrentTimeSlice == 0 && mode != MatchMode.Replay && ReadLineup(now);
        PrepareMatchNames(now);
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
            needLeagueFixture ? ReadLeagueFixture() : null, names: fixtureNames);
        ObservePlayback(snapshot, now);
    }

    [HideFromIl2Cpp]
    private void ClearMatchPresentationData()
    {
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
        fixtureNames = null;
        nextFixtureNameScan = 0;
        nextRosterScan = 0;
        ResetNamePreparation();
        nameLibrary.Cache.ReleaseNames();
        requestedVoiceLibrary?.RemoveNames();
        voiceLock.ReleaseNames();
    }

    [HideFromIl2Cpp]
    private void ObservePlayback(MatchSnapshot snapshot, float now)
    {
        var decision = commentary.Observe(snapshot, now, speaker != null && speaker.isPlaying,
            cue => voiceLock.ForCue(cue, requestedVoiceSignature).HasRecording(cue));
        if (decision.StopCurrent && speaker != null && speaker.isPlaying)
        {
            speaker.Stop();
            recentCommentary.MarkEnded(now);
            fadeStarted = -1f;
            Record("按比赛信号停止当前播报。");
        }
        if (decision.FadeCurrent && fadeStarted < 0f)
            Fade(now);
        if (decision.Next != null && !Play(decision.Next, voiceLock.ForCue(decision.Next, requestedVoiceSignature), now,
                recordRepetition: snapshot.Mode != MatchMode.Replay || !commentary.HasFinished))
            commentary.MarkPlaybackFailed(speaker != null && speaker.isPlaying);
        if (commentary.HasFinished && !repetition.HasCountedCurrent && repetition.FinishMatch(ReadFixtureId()))
        {
            Record($"最近比赛播报统计已更新：{repetition.CompletedMatches} 场。");
            SaveRepetition();
        }
    }

    private void ObserveStatisticsSave()
    {
        try
        {
            if (!MultiplayerManager.Exists())
                return;
            var state = MultiplayerManager.Instance.GameState;
            if (!statisticsSession.Observe(state is GameState.GameWorld or GameState.Match, state == GameState.MainMenu))
                return;
            repeatPlanningStop?.Cancel();
            ResetAdaptiveBatch();
            repetition.Restore(repetitionStore.Read(statisticsSession.Active));
            repeatBacklog.Replace(null, Array.Empty<RepetitionPlanItem>());
            if (state != GameState.MainMenu)
                Record(statisticsSession.Active == null ? "未确认本次载入的存档，统计暂存于本次运行。" :
                    $"已识别本次载入存档，恢复最近 {repetition.CompletedMatches} 场统计。");
        }
        catch (Exception)
        {
            if (!reportedStatisticsStateFailure)
                Record("暂时无法读取游戏的读档状态，播放继续。");
            reportedStatisticsStateFailure = true;
        }
    }

    private void SaveRepetition()
    {
        if (statisticsSession.WritableIdentity is not { } identity)
            return;
        try { repetitionStore.Write(identity, repetition.Export()); }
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
                repeatPlanningStop?.Cancel();
                ResetAdaptiveBatch();
                repetition.Clear();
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
        {
            speaker.Stop();
            recentCommentary.MarkEnded(now);
            fadeStarted = -1f;
        }
    }

    private void Fade(float now)
    {
        fadeStarted = now;
        Record("离开当前播放时机，开始淡出。");
    }

    [HideFromIl2Cpp]
    private bool Play(CommentaryCue cue, RecordingCatalog activeRecordings, float now, bool recordRepetition)
    {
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
            recentCommentary.MarkEnded(now);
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
            playingSelection = selection;
            recentCommentary.MarkStarted(selection);
            activeRecordings.MarkPlayed(selection);
            if (recordRepetition && repetition.Played(selection, cue.Scene))
                SaveRepetition();
            foreach (var part in selection.History)
                BaseVoiceCache.MarkNamePlayed(part.NamePath);
            commentary.MarkPlaybackStarted(cue, now, selection.History.Any(part =>
                part.Position.StartsWith("names/player/", StringComparison.Ordinal)));
            Record($"已开播：{name}，{cue.Scene}，{cue.Source}，{cue.Clock}");
            return true;
        }
        Record($"录音未能开播：{name}");
        return false;
    }

    [HideFromIl2Cpp]
    private void PrepareMatchNames(float now)
    {
        if (requestedVoiceLibrary == null || string.IsNullOrEmpty(requestedVoiceSignature))
            return;
        try
        {
            if (!numberFragmentsQueued)
            {
                ReadCachedNames(CommentaryNumbers.Fragments);
                foreach (var fragment in CommentaryNumbers.Fragments)
                    QueueNameVoice(fragment);
                numberFragmentsQueued = true;
            }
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
                {
                    roster = MatchPlayer.UpdateRoster(roster, additions);
                    var namesToPrepare = nameLibrary.PrepareRoster(additions);
                    ReadCachedNames(namesToPrepare);
                    foreach (var line in namesToPrepare)
                        QueueNameVoice(line);
                }
            }
            if (fixtureNames?.Competition == null && now >= nextFixtureNameScan)
            {
                nextFixtureNameScan = now + 1f;
                if (ReadFixtureNames() is not { } names)
                    return;
                var home = nameLibrary.Team(names.Home);
                var away = nameLibrary.Team(names.Away);
                var ids = setup.UniqueIds;
                var competitionId = ids.subCompUniqueId > 0 ? ids.subCompUniqueId : ids.parentCompUniqueId;
                BaseVoiceLine? competition = competitionId > 0 && !string.IsNullOrWhiteSpace(names.Competition)
                    ? nameLibrary.Competition(names.Competition) : null;
                if (fixtureNames != null && (!competition.HasValue ||
                    fixtureNames.Home != home.Position || fixtureNames.Away != away.Position))
                    return;
                var pieces = new List<BaseVoiceLine>(NameVoiceLibrary.FixtureFragments) { home, away };
                if (competition.HasValue)
                    pieces.Add(competition.Value);
                ReadCachedNames(pieces);
                foreach (var piece in pieces)
                    QueueNameVoice(piece);
                fixtureNames = new FixtureNameAudio(home.Position, away.Position, "named-fragments/versus", competition?.Position);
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
    private PlayerNameAudio ReadPlayerName(MatchFrame frame, int index, MatchCommentaryEvent matchEvent,
        string code, string team, bool goal)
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
            else
                resolved = MatchPlayer.Resolve(team, ids, roster,
                    requireSingleParticipant: code == NameVoiceLibrary.InterceptionEvent);
            if (resolved is not { } player)
                return default;
            var position = QueueNameVoice(nameLibrary.Player(player, use.Value));
            return use.Value switch
            {
                PlayerNameUse.Possession or PlayerNameUse.Penalty => new PlayerNameAudio(position, null, null),
                PlayerNameUse.Attack => new PlayerNameAudio(null, position, null),
                _ => new PlayerNameAudio(null, null, position),
            };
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

    private string QueueNameVoice(BaseVoiceLine line)
    {
        if (ReferenceEquals(nameLibrary.CacheFor(line, baseVoiceCache), nameLibrary.Cache))
            nameLibrary.Cache.ProtectName(requestedVoiceSignature, line);
        if (requestedNames.Add(line) && !requestedVoiceLibrary.HasRecordingAt(line.Position))
            pendingNames.Add(line);
        return line.Position;
    }

    [HideFromIl2Cpp]
    private void ReadCachedNames(IEnumerable<BaseVoiceLine> lines)
    {
        ReadFallbackParts(lines);
        var missing = lines.Where(line => !requestedNames.Contains(line) && !requestedVoiceLibrary.HasRecordingAt(line.Position)).Distinct();
        foreach (var batch in missing.GroupBy(line => nameLibrary.CacheFor(line, baseVoiceCache)))
        {
            batch.Key.ReadAvailable(requestedVoiceSignature, batch.ToArray(), (line, recording) =>
            {
                requestedNames.Add(line);
                requestedVoiceLibrary.Add(line.Scene, recording, line.Position);
                PublishToMatch(line, recording);
            });
        }
    }

    [HideFromIl2Cpp]
    private void ReadFallbackParts(IEnumerable<BaseVoiceLine> lines)
    {
        foreach (var batch in lines.GroupBy(line => nameLibrary.CacheFor(line, baseVoiceCache)))
            voiceLock.ReadFallbackParts(requestedVoiceSignature, batch.Key, batch.ToArray());
    }

    private void PublishNameVoice()
    {
        if (readingNames != null)
        {
            var finished = readingNames.Completion.IsCompleted;
            var progress = readingNames.DrainInto(requestedVoiceLibrary, PublishToMatch);
            if (progress?.Failure is { } failure)
            {
                nameVoiceMessage = failure switch
                {
                    VoiceServiceFailure.InvalidCredentials => "名称补录暂停，配音密钥无效。",
                    VoiceServiceFailure.NoBalance => "名称补录暂停，配音额度不足。",
                    VoiceServiceFailure.TryAgain => "名称补录暂停，暂时连不上配音服务。",
                    VoiceServiceFailure.InvalidRequest => "名称补录暂停，请检查配音设置。",
                    VoiceServiceFailure.InvalidAudio => "名称补录暂停，收到的录音无法播放。",
                    _ => "名称补录暂停，请检查名称库容量或磁盘空间。",
                };
                Record(nameVoiceMessage);
            }
            if (!finished)
                return;
            if (progress is { Failure: null } completed && completed.Ready == completed.Total)
                nameVoiceMessage = null;
            readingNames.Dispose();
            readingNames = null;
        }
        if (pendingNames.Count == 0 || readingVoice != null)
            return;
        var profile = requestedVoiceChoice;
        var (cache, batch) = nameLibrary.TakePreparationBatch(pendingNames, baseVoiceCache);
        readingNames = new BaseVoiceRun(cache, requestedVoiceSignature, batch,
            voiceGenerationEnabled ? (line, token) => speech.SynthesizeAsync(profile, line.Text, token, line.Direction, line.Delivery) : null);
    }

    [HideFromIl2Cpp]
    private void PublishToMatch(BaseVoiceLine line, Recording recording)
    {
        if (recording.NamePath != null)
            nameLibrary.Cache.ProtectNamePath(recording.NamePath);
        if (requestedVoiceSignature != null)
            missingAudio.Complete(BaseVoiceCache.VoiceKey(requestedVoiceSignature),
                line.Position ?? RecordingCatalog.DefaultPosition(line.Scene));
        voiceLock.PublishRecording(requestedVoiceSignature, line, recording);
    }

    private void ResetNamePreparation()
    {
        readingNames?.Dispose();
        readingNames = null;
        requestedNames.Clear();
        pendingNames.Clear();
        numberFragmentsQueued = false;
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
            if (failure is VoiceServiceException { Failure: VoiceServiceFailure.Capacity } &&
                adaptiveCapacity.Defer(adaptiveJobProfile, adaptiveRequest.Position, adaptiveRetired, finishedAudio))
            {
                if (finishedAudio == null && adaptiveIsRepeat && adaptiveDraft is { } waitingDraft &&
                    adaptiveStatisticsGeneration == statisticsSession.Generation)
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
                var pauseReason = failure switch
                {
                    VoiceServiceException { Failure: VoiceServiceFailure.NoBalance } => "配音服务额度不足。",
                    VoiceServiceException { Failure: VoiceServiceFailure.InvalidCredentials } => "请检查配音密钥。",
                    VoiceServiceException { Failure: VoiceServiceFailure.InvalidRequest } => "请检查配音配置。",
                    HttpRequestException { StatusCode: { } status } when (int)status is 400 or 401 or 402 or 403 or 404 or 422 =>
                        "请检查写词服务配置和额度。",
                    InvalidDataException or System.Text.Json.JsonException => "写词服务未返回可用台词。",
                    _ => null,
                };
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
            var missing = missingAudio.Next(key, position => adaptiveCapacity.Allows(position, null));
            if (!missing.HasValue && !UpdateRepeatPlan(key))
                return;
            RepetitionPlanItem? repeating = null;
            if (!missing.HasValue)
            {
                bool CanPrepare(RepetitionPlanItem item) => adaptiveCapacity.Allows(item.Position, item.Retired);
                repeating = repeatBacklog.Next(key, item => CanPrepare(item) &&
                    (adaptiveBatchDrafts.Has(AdaptiveBatchTarget.From(item)) ||
                        adaptiveCapacity.Waiting(item.Position, item.Retired) != null));
                if (!repeating.HasValue)
                {
                    if (adaptiveBatch != null)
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
            adaptiveStatisticsGeneration = statisticsSession.Generation;
        }
        var request = adaptiveRequest;
        var retired = adaptiveRetired;
        var voiceProfile = requestedVoiceChoice;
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
        adaptiveDraftKey = draftKey;
        adaptiveJob = Task.Run(async () =>
        {
            try
            {
                if (prepared == null)
                {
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
                            (item, known, token) => AdaptiveLineWriter.WriteAsync(adaptiveWriter, textProfile, item.Scene, item.Position, token, known),
                            cancellation, starterTexts, retired).ConfigureAwait(false);
                    else
                        baseVoiceCache.EnsureAdaptiveCapacity(signature, request.Position, retired);
                    prepared = await baseVoiceCache.PrepareAdaptiveAudio(draft.Value,
                        (line, token) => speech.SynthesizeAsync(voiceProfile, line.Text, token, line.Direction, line.Delivery),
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
    private void ResetAdaptiveBatch()
    {
        adaptiveBatchStop?.Cancel();
        adaptiveBatchDrafts.Clear();
        adaptiveBatchRetry.Reset();
    }

    [HideFromIl2Cpp]
    private void StartAdaptiveBatch((AdaptiveBatchTarget Target, int Count)[] plan, string signature, ModelChoice writer)
    {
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
            var lines = await AdaptiveLineWriter.WriteBatchAsync(adaptiveWriter, writer, tasks, cancellation).ConfigureAwait(false);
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
            if (!adaptiveIsRepeat || adaptiveStatisticsGeneration != statisticsSession.Generation)
                adaptiveInventoryRevision++;
        }
        voiceLock.PublishRecording(adaptiveVoiceSignature, line, recording, adaptiveRetired);
        if (adaptiveIsRepeat && adaptiveStatisticsGeneration == statisticsSession.Generation)
            repeatBacklog.Complete(adaptiveRequest.VoiceKey, adaptiveRequest.Position);
        missingAudio.Complete(adaptiveRequest);
        if (adaptiveIsRotation && adaptiveStatisticsGeneration == statisticsSession.Generation)
        {
            repetition.MarkRotated(adaptiveRequest.VoiceKey);
            SaveRepetition();
        }
        Record($"{(adaptiveIsRotation ? "换新" : "补录")}已就绪：{line.Scene}，{line.Position}");
        return true;
    }

    [HideFromIl2Cpp]
    private bool UpdateRepeatPlan(string key)
    {
        var input = (key, repetition.Revision, Inventory: adaptiveInventoryRevision, repetition.Window, configuration.AverageRepeatsTarget,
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
        if (repetition.CompletedMatches == 0 || requestedVoiceLibrary == null)
            return false;
        var recorded = repetition.Snapshot();
        var catalog = requestedVoiceLibrary.Snapshot();
        var target = configuration.AverageRepeatsTarget;
        var share = configuration.CrossMatchRepeatRatio;
        var canRotate = repetition.CanRotate(key, configuration.CrossMatchRotationGap);
        var priorInventoryInput = input;
        priorInventoryInput.Inventory = lastRepeatPlan.Inventory;
        var pendingRotations = !canRotate && priorInventoryInput == lastRepeatPlan ? repeatBacklog.RotatePositions(key) : null;
        repeatPlanInput = input;
        repeatPlanningStop = CancellationTokenSource.CreateLinkedTokenSource(adaptiveStop.Token);
        var cancellation = repeatPlanningStop.Token;
        repeatPlanning = Task.Run(() => recorded.Plan(catalog, target, cancellation)
            .Concat(canRotate || pendingRotations?.Count > 0
                ? recorded.PlanRotations(catalog, target, share).Where(item => canRotate || pendingRotations.Contains(item.Position))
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
            var nameAudio = terminalOnly ? default : ReadPlayerName(frame, index, matchEvent, code, team, isGoal);
            signals.Add(new MatchSignal(index, matchEvent.TimeSlice, code, display, team,
                nameAudio: nameAudio,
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
        SaveLoadObserver.Detach();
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
        ResetNamePreparation();
        speechHttp?.Dispose();
        if (playingClip != null)
            Destroy(playingClip);
    }

    private void Record(string message) => playbackLog.Write(message);
}
