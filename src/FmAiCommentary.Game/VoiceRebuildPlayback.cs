using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.Attributes;

namespace FmAiCommentary;

public sealed partial class MatchPlaybackProbe
{
    private VoiceRebuildPlan runningRebuild;
    private (string WriterKey, string VoiceKey) runningRebuildCredentials;
    private Task rebuildTask;
    private CancellationTokenSource rebuildStop;
    private (string Key, string Voice) attemptedRebuild;
    private string rebuildStatus = "";

    private void UpdateVoiceRebuild()
    {
        var plan = configuration?.ApplicableVoiceRebuild;
        var writer = configuration?.SelectedTextModel;
        var voice = configuration?.SelectedVoice;
        if (rebuildTask != null)
        {
            if (!rebuildTask.IsCompleted)
            {
                if (configuration?.Enabled != true || plan?.Key != runningRebuild.Key || !runningRebuild.Matches(writer, voice) ||
                    runningRebuildCredentials != (writer?.ApiKey, voice?.ApiKey))
                    rebuildStop.Cancel();
                return;
            }
            var finished = rebuildTask;
            var completed = runningRebuild;
            var canceledBySettings = rebuildStop.IsCancellationRequested;
            rebuildTask = null;
            runningRebuild = null;
            runningRebuildCredentials = default;
            rebuildStop.Dispose();
            rebuildStop = null;
            if (!finished.IsCompletedSuccessfully)
            {
                if (canceledBySettings) attemptedRebuild = default;
                var reason = finished.Exception?.GetBaseException();
                Record($"录音重录已暂停，旧录音仍可播放。{reason?.GetType().Name}");
                if (plan?.Key == completed.Key)
                {
                    var detail = reason switch
                    {
                        VoiceServiceException { Failure: VoiceServiceFailure.Capacity or VoiceServiceFailure.Storage } => "请检查配音库容量或磁盘空间。",
                        VoiceServiceException { Failure: VoiceServiceFailure.NoBalance } => "请检查配音账号余额。",
                        VoiceServiceException { Failure: VoiceServiceFailure.InvalidCredentials } => "请检查配音密钥。",
                        _ => "",
                    };
                    ShowRebuildStatus($"录音重录已暂停，旧录音仍可播放。{detail}重启游戏可继续。");
                }
                return;
            }
            try
            {
                var updated = configuration.FinishVoiceRebuild(configPath, completed);
                ApplyConfiguration(updated);
                attemptedRebuild = default;
                ReadSelectedVoice(refresh: true, preserveLockedMatch: true);
                Record("重录库已全部准备完成，下一场可采用新录音库。");
                ShowRebuildStatus("重录完成，新录音从下一场开始使用。");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Record("已保留重录结果，配置已变化或无法写入，重新启动后可继续。");
                ShowRebuildStatus("已保留重录结果。请检查配置文件，重启游戏可继续。");
            }
            return;
        }
        if (plan == null) attemptedRebuild = default;
        if (configuration?.Enabled != true || plan == null || (plan.Key, plan.Voice) == attemptedRebuild) return;
        StartVoiceRebuild(plan, writer, voice);
    }

    private void ShowRebuildStatus(string message)
    {
        rebuildStatus = message;
        if (!panelOpen || settingsTab != SettingsTab.Style || profileDialog != null) return;
        ReadSettingsInputs();
        configMessage = message;
        RenderSettings();
    }

    [HideFromIl2Cpp]
    private void StartVoiceRebuild(VoiceRebuildPlan plan, ModelChoice writer, ModelChoice voice)
    {
        attemptedRebuild = (plan.Key, plan.Voice);
        runningRebuild = plan;
        runningRebuildCredentials = (writer.ApiKey, voice.ApiKey);
        rebuildStop = CancellationTokenSource.CreateLinkedTokenSource(adaptiveStop.Token);
        var token = rebuildStop.Token;
        rebuildTask = Task.Run(() => VoiceRebuildRun.PrepareAsync(plan, starterDirectory, baseVoiceCache, voice,
            (tasks, stop) => AdaptiveLineWriter.WriteAsync(adaptiveWriter, writer, tasks, stop, style: plan.Style),
            (line, stop) => SynthesizeChecked(voice, line, stop, SpeechPurpose.Starter), token), token);
    }
}
