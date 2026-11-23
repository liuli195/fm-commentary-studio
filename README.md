# FM AI解说员

为 Football Manager（足球经理）从头开发的独立解说插件。在比赛中按事件播放中文解说，支持播报球员名、球队名和赛事名，并根据实播情况自动丰富语音。最小可用版在足球经理 27 上验证。按 `F8` 可以查看准备状态和切换已配置的模型。

项目正在开发。当前可以在游戏外验证一条开球播报。已确认的设计和待验证事项见 [项目方案](docs/plan.md)，统一用语见 [项目术语](GLOSSARY.md)，开发约定见 [AGENTS.md](AGENTS.md)。

## 目录

- `src/` 存放游戏外播报验证代码。
- `tests/` 存放测试和自建样例。
- `docs/` 存放方案和使用说明。
- `myspec/` 存放开发需求与任务。

## 准备开发环境

在 Windows（视窗系统）上安装 Git（版本管理工具）和 uv（Python 环境管理工具）。在仓库根目录运行以下 PowerShell（Windows 命令行）命令。uv 会按项目指定的 Python 3.12（编程运行环境）准备独立的 `.venv`，本阶段无需安装第三方 Python 包。

```powershell
uv sync --locked
uv run --locked python -m unittest discover -s tests -v
```

## 试听一条开球解说

准备一条本机 WAV（音频格式）文件，或用下面的命令让 Windows 自带的中文音色生成一句项目原创示例。音频写入本地忽略目录 `.local/`。如果系统没有中文语音，可以把命令最后的文件路径换成自己的 WAV。

```powershell
Add-Type -AssemblyName System.Speech
$voice = [System.Speech.Synthesis.SpeechSynthesizer]::new()
try {
    $voice.SelectVoiceByHints(
        [System.Speech.Synthesis.VoiceGender]::NotSet,
        [System.Speech.Synthesis.VoiceAge]::NotSet,
        0,
        [System.Globalization.CultureInfo]::GetCultureInfo('zh-CN')
    )
    New-Item -ItemType Directory -Path .local -Force | Out-Null
    $voice.SetOutputToWaveFile((Join-Path (Get-Location) '.local/sample-kickoff.wav'))
    $voice.Speak('哨声响起，比赛开始，双方迅速展开争夺。')
} finally {
    $voice.Dispose()
}
uv run --locked python -m src.fm_ai_commentary.replay .local/sample-kickoff.wav
```

播放后会显示比赛里的播报时间、场景和文件名。这个样例使用自建开球事件和一条本机录音。正式游戏接入和配音服务见项目方案。

## 游戏接入的第一项验收

以下是下一票的安装和验收约定，当前第一票只提供上面的游戏外样例。

1. 在未启用其他解说插件的测试环境，用 Steam（游戏平台）的「浏览本地文件」打开包含 `fm.exe` 的游戏目录。确认测试环境已准备好 BepInEx（游戏插件加载器），保留待改文件的备份。独立分发包是否能一步复制完成，随最后一票验收。
2. 游戏接入样例准备好后，把自己构建的 `FmAiCommentary.dll`（插件程序）和本机生成的 `sample-kickoff.wav`（开球录音）放入游戏目录下的 `BepInEx/plugins/FM-AI-Commentary/`。开球样例不需要模型密钥。
3. 启动游戏、载入测试存档，全程不按 `F8`，进入一场比赛。查看插件目录的 `probe.log`（本地验证记录），依次核对插件加载、游戏开球事件和实际开播三条记录，再对照听到的台词。加载失败时记录游戏版本及加载器报错；没有声音时先区分未读到开球和录音播放失败。
4. 结束测试后退出游戏，移除这次新增的 `FM-AI-Commentary` 目录。测试产物、真实比赛记录和存档保留在本机。

## 保护本机参考资料

新工作目录优先将参考资料放在仓库外。需要在仓库内查阅时，统一放到已忽略的 `docs/references/`；本机生成音频放进 `.local/`。使用 `git check-ignore -- docs/references/README.md` 核对忽略是否生效，提交前用 `git diff --cached --name-only` 逐项核对暂存文件。第三方插件、反编译文件、原音频、存档、真实比赛日志、模型和密钥都留在本机。

仓库内自有内容采用 MIT 开源许可证。
