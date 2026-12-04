# FM AI解说员

为 Football Manager（足球经理）从头开发的独立解说插件。在比赛中按事件播放中文解说，支持播报球员名、球队名和赛事名，并根据实播情况自动丰富语音。最小可用版在足球经理 27 上验证。按 F8（解说设置快捷键）可以配置和测试模型、修改解说风格、查看用量。

项目正在开发。早期样例已在游戏内播出开球。比赛事件、录音选择和播放顺序可以用自建样例在游戏外验证。已确认的设计和待验证事项见 [项目方案](docs/plan.md)，统一用语见 [项目术语](GLOSSARY.md)，开发约定见 [AGENTS.md](AGENTS.md)。

## 目录

- `src/` 存放游戏外播报验证及插件代码。
- `tests/` 存放测试和自建样例。
- `docs/` 存放方案和使用说明。
- `myspec/` 存放开发需求与任务。

## 准备开发环境

在 Windows（视窗系统）上安装 Git（版本管理工具）、uv（Python 环境管理工具）和 .NET 10 SDK（编译工具）。在仓库根目录运行以下 PowerShell（Windows 命令行）命令。uv 会按项目指定的 Python 3.12（编程运行环境）准备独立的 `.venv`。游戏外测试使用自建样例，可以在新电脑直接运行。

```powershell
uv sync --locked
uv run --locked python -m unittest discover -s tests -v
dotnet run --project tests/FmAiCommentary.AudioCheck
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

游戏接入样例验证加载、比赛事件和实际开播。开发时先按上节生成开球录音，再用 .NET 10 SDK（编译工具）构建插件。把示例里的路径改为测试机上已经准备好加载器的游戏目录。

```powershell
$env:FM27GameDir = 'D:/SteamLibrary/steamapps/common/Football Manager 27'
dotnet build src/FmAiCommentary.Game/FmAiCommentary.Game.csproj -c Release
./tests/check-game-registration.ps1 src/FmAiCommentary.Game/bin/Release/net6.0/FmAiCommentary.dll
dotnet run --project tests/FmAiCommentary.AudioCheck -- .local/sample-kickoff.wav
dotnet run --project tests/FmAiCommentary.AudioCheck -- --check-game-settings src/FmAiCommentary.Game/bin/Release/net6.0/FmAiCommentary.dll
```

产物在 `src/FmAiCommentary.Game/bin/Release/net6.0/FmAiCommentary.dll`。

第 05 票的 Windows 64 位本机整包可在本机组装。完成上述编译后，将 [加载器官方固定版本](https://builds.bepinex.dev/projects/bepinex_be/791/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.791%2Bb782da4.zip) 保存到 `.local/bepinex-791-win-x64.zip`，将 [引擎基础文件](https://unity.bepinex.dev/libraries/6000.3.18.zip) 保存到 `.local/6000.3.18.zip`。组包时按 [材料清单](tools/loader-materials.json) 下载缺少的许可和源码并校验。材料已齐备时，可以去掉 `--fetch-materials` 做离线打包。

```powershell
.venv/Scripts/python.exe tools/package_windows.py .local/bepinex-791-win-x64.zip .local/FM-AI-Commentary-win-x64-candidate.zip --unity-libs .local/6000.3.18.zip --materials .local/loader-materials --fetch-materials
```

见 [整包验收安装说明](docs/install-windows.md)。

上面的命令检查已知的字体调用和组件注册参数问题。面板能否打开、文字能否显示、选项能否点击，需要进游戏确认。按 F8 打开面板，查看标题、写词、配音和选项是否都显示中文。分别切换写词和配音选项，关闭面板再打开，确认两项选择都已保留。

1. 在未启用其他解说插件的测试环境，用 Steam（游戏平台）的「浏览本地文件」打开包含 `fm.exe` 的游戏目录。确认测试环境已准备好 BepInEx（游戏插件加载器），保留待改文件的备份。独立分发包是否能一步复制完成，随最后一票验收。
2. 游戏接入样例准备好后，把构建输出的 `FmAiCommentary.dll`（插件程序）和本机生成的 `sample-kickoff.wav`（开球录音）放入游戏目录下的 `BepInEx/plugins/FM-AI-Commentary/`。开球样例不需要模型密钥。
3. 启动游戏、载入测试存档，全程不按 `F8`，用精彩片段模式从开球前进入比赛。查看插件目录的 `probe.log`（本地验证记录），核对「插件已加载」「录音已解码」「录音已挂到播放器」和「已开播」，再对照实际声音。开球行的来源是 `clock`（比赛时钟）时，记录为时钟触发。来源是 `EventKickOff`（游戏开球事件）时，记录为事件触发。如果游戏自带的哨声和观众声也听不到，先检查系统音量混合器是否对游戏单独静音。
4. 结束测试后退出游戏，移除这次新增的 `FM-AI-Commentary` 目录。测试产物、真实比赛记录和存档保留在本机。

同一次验证可以加入自建录音。按具体类别放入对应目录，例如用 `audio/onetwopass/` 测二过一、`audio/heldsave/` 测门将抱住球、`audio/cornerawarded/` 测判给角球、`audio/cornertaken/` 测角球开出。危险进攻可使用 `audio/dangerousattack/alert/`。保持精彩片段播放，核对游戏事件、录音位置和实际听到的语音。F8 面板的写词和配音选项可用本机样例验证保存，样例不会请求模型接口。

## 模型配置样例

首次启动会准备完整配置。在 F8（解说设置快捷键）的「服务设置」选择模型、填写完整请求地址和密钥。写词支持 OpenAI（解说模型服务商）的响应或聊天格式，也支持 Anthropic（提供 Claude 模型的服务商）的消息格式。DeepSeek（深度求索）选聊天格式并填写服务提供的完整地址。配音填写豆包的音色编号和密钥。可分别测试未保存的资料，点击「保存设置」后生效。多套模型可在同一份配置内用不同编号保存。[配置样例](src/FmAiCommentary.Game/Assets/config.example.json)

「解说风格」里保存的整段文字用于后续新写词。已有文稿和合格录音可以继续使用。初次准备按场景写出 89 条固定文稿并配音，重启后继续补缺。

在配置文件调整智能解说单句上限 `tacticalAnalysisMaxBillableCharacters`（默认 100 个计费字符）和 `matchStreamingBudgetCharacters`（单场实时配音上限，默认 1,000 个计费字符）。常用汉字按两个计费字符估算，中文标点按一个。单场上限填 0 即关闭实时配音，已有固定录音照常播放。

「用量统计」默认显示最近 30 天，可选最近 7 天或全部，查看解说模型输入、输出词元和配音估算计费字符，以及各项场均用量。数字放得下时完整显示，空间不足时自动缩写。网页搜索并入解说模型，后台准备和连接测试也计入总量。切到「场次明细」，点选一场即可查看终场比分和各模型的请求次数、用量，缺失项显示「未记录」。

新装默认开启联网搜索，旧配置保留已明确的选择。使用响应接口且服务支持搜索时，插件会用当前解说模型查现实背景。要关闭搜索，可在配置文件中将 `backgroundSearch.enabled`（后台网页搜索开关）设为 `false`（关闭）。[设置和用量说明](docs/install-windows.md#智能解说的背景资料)

首版配音使用豆包语音合成 3.0。在火山引擎同一个项目内开通 3.0，把可用于 3.0 的音色编号填入 `voice`（音色编号），再填该项目的 `apiKey`（调用密钥）。保留样例里的 `provider`（服务提供方）和 `model`（模型名）。配音先用一句话交代足球解说的背景，再由每条打底单独指定语气、语速和音量。新配音使用豆包的默认音高，未设置的语速和音量也使用服务默认值。选择配音后，插件会在后台请求缺少的打底录音，已开赛的比赛继续用本场音色。密钥留空时只读取本机已有录音。 [火山引擎 3.0 语音接口](https://docs.volcengine.com/docs/doubao-voice/seed-tts-3-0-http-streaming?lang=zh)

## 保护本机参考资料

新工作目录优先将参考资料放在仓库外。需要在仓库内查阅时，统一放到已忽略的 `docs/references/`；本机生成音频放进 `.local/`。使用 `git check-ignore -- docs/references/README.md` 核对忽略是否生效，提交前用 `git diff --cached --name-only` 逐项核对暂存文件。第三方插件、反编译文件、原音频、存档、真实比赛日志、模型和密钥都留在本机。

仓库内自有内容采用 MIT 开源许可证。
