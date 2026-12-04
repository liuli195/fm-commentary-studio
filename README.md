# FM AI解说员

为 Football Manager（足球经理）从头开发的独立解说插件。在比赛中按事件播放中文解说，支持播报球员名、球队名和赛事名，并根据实播情况自动丰富语音。最小可用版在足球经理 27 上验证。按 `F8` 可以查看准备状态和切换已配置的模型。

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
dotnet run --project tests/FmAiCommentary.AudioCheck -- .local/sample-kickoff.wav
dotnet run --project tests/FmAiCommentary.AudioCheck -- --check-game-settings src/FmAiCommentary.Game/bin/Release/net6.0/FmAiCommentary.dll
```

产物在 `src/FmAiCommentary.Game/bin/Release/net6.0/FmAiCommentary.dll`。

第 05 票的 Windows 64 位本机整包可在本机组装。完成上述编译后，将 [加载器官方固定版本](https://builds.bepinex.dev/projects/bepinex_be/791/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.791%2Bb782da4.zip) 保存到 `.local/bepinex-791-win-x64.zip`，将 [引擎基础文件](https://unity.bepinex.dev/libraries/6000.3.18.zip) 保存到 `.local/6000.3.18.zip`。组包时按 [材料清单](tools/loader-materials.json) 下载缺少的许可和源码并校验。材料已齐备时，可以去掉 `--fetch-materials` 做离线打包。

```powershell
.venv/Scripts/python.exe tools/package_windows.py .local/bepinex-791-win-x64.zip .local/FM-AI-Commentary-win-x64-candidate.zip --unity-libs .local/6000.3.18.zip --materials .local/loader-materials --fetch-materials
```

见 [整包验收安装说明](docs/install-windows.md)。

设置面板改动另做游戏内回归检查。按 F8 打开面板，确认标题、写词、配音和选项都显示中文。分别切换两项，关掉面板再打开，确认界面仍能显示并保留选择。上面的命令只能检查已知的字体调用问题，游戏内检查用于确认实际打开、显示和点击。

1. 在未启用其他解说插件的测试环境，用 Steam（游戏平台）的「浏览本地文件」打开包含 `fm.exe` 的游戏目录。确认测试环境已准备好 BepInEx（游戏插件加载器），保留待改文件的备份。独立分发包是否能一步复制完成，随最后一票验收。
2. 游戏接入样例准备好后，把构建输出的 `FmAiCommentary.dll`（插件程序）和本机生成的 `sample-kickoff.wav`（开球录音）放入游戏目录下的 `BepInEx/plugins/FM-AI-Commentary/`。开球样例不需要模型密钥。
3. 启动游戏、载入测试存档，全程不按 `F8`，用精彩片段模式从开球前进入比赛。查看插件目录的 `probe.log`（本地验证记录），核对「插件已加载」「录音已解码」「录音已挂到播放器」和「已开播」，再对照实际声音。开球行的来源是 `clock`（比赛时钟）时，记录为时钟触发。来源是 `EventKickOff`（游戏开球事件）时，记录为事件触发。如果游戏自带的哨声和观众声也听不到，先检查系统音量混合器是否对游戏单独静音。
4. 结束测试后退出游戏，移除这次新增的 `FM-AI-Commentary` 目录。测试产物、真实比赛记录和存档保留在本机。

同一次验证可以加入自建录音。按具体类别放入对应目录，例如用 `audio/onetwopass/` 测二过一、`audio/heldsave/` 测门将抱住球、`audio/cornerawarded/` 测判给角球、`audio/cornertaken/` 测角球开出。危险进攻可使用 `audio/dangerousattack/alert/`。保持精彩片段播放，核对游戏事件、录音位置和实际听到的语音。F8 面板的写词和配音选项可用本机样例验证保存，样例不会请求模型接口。

## 模型配置样例

把 [配置样例](src/FmAiCommentary.Game/Assets/config.example.json) 复制到插件目录并命名为 `config.json`。写词使用 OpenAI 兼容格式（多家服务共用的请求格式）。在 `endpoint`（完整请求地址）填服务提供的原址，在 `model`（模型名）填所选模型，并设置 `apiType`（接口类型）。`chat-completions`（聊天接口）继续写词和使用已有背景，旧配置省略该项时沿用此方式。`responses`（响应接口）支持写词，也可在同一个完整地址调用模型的网页搜索工具。账号需要密钥时，填写 `apiKey`。想保存多个写词模型或配音设置，在同一份文件内增加条目并使用独立的编号。游戏内按 `F8` 可以查看准备进度、从下拉菜单选择已配置的条目。比赛开始后保持音色一致，同音色的新录音从下一次适用事件起可用。

`matchStreamingBudgetYuan`（单场流式配音预算）默认为 0.15 元，填 0 关闭智能解说的流式配音。修改后重开 `F8` 面板读取配置，本场按新配置计算上限。每次进入比赛都按配置从零累计用量，退出重进同一场也重新计算。暂停、回放、中场和加时沿用本次余额。预算只计比赛流式语音，写词、网页搜索和后台补录各自计量。余额不足时停止当场智能播报，精彩和普通固定录音继续播放。

安装包带提示词和场景清单。选择写词模型与音色后，首次启动自动写出 89 条固定文稿并配音，已有合格录音可复用。比赛事件播放固定录音，射门只播结果。智能解说会根据现场走势、同一存档里已确认的球员经历和有出处的现实背景，选一句适合当下的话。可在配置文件的 `commentaryStyle`（解说风格）填写自己的风格，留空使用默认风格。重启后继续准备缺失项。

正常进比赛即可使用本机资料。需要查现实背景时，把 `backgroundSearch.enabled`（后台网页搜索开关）改为 `true`（开启）。搜索与写词共用当前选中的模型、服务地址和密钥。服务或模型不支持网页搜索时，继续使用已有资料。默认关闭，仍可读取已有资料。比赛不会等搜索。相同问题只排一次，晚到的资料留给下一次合适的开口。搜索由服务商另行计费。详见[设置和用量说明](docs/install-windows.md#智能解说的背景资料)。

首版配音使用豆包语音合成 3.0。在火山引擎同一个项目内开通 3.0，把可用于 3.0 的音色编号填入 `voice`（音色编号），再填该项目的 `apiKey`（调用密钥）。保留样例里的 `provider`（服务提供方）和 `model`（模型名）。配音先用一句话交代足球解说的背景，再由每条打底单独指定语气、语速和音量。新配音使用豆包的默认音高，未设置的语速和音量也使用服务默认值。选择配音后，插件会在后台请求缺少的打底录音，已开赛的比赛继续用本场音色。密钥留空时只读取本机已有录音。 [火山引擎 3.0 语音接口](https://docs.volcengine.com/docs/doubao-voice/seed-tts-3-0-http-streaming?lang=zh)

## 保护本机参考资料

新工作目录优先将参考资料放在仓库外。需要在仓库内查阅时，统一放到已忽略的 `docs/references/`；本机生成音频放进 `.local/`。使用 `git check-ignore -- docs/references/README.md` 核对忽略是否生效，提交前用 `git diff --cached --name-only` 逐项核对暂存文件。第三方插件、反编译文件、原音频、存档、真实比赛日志、模型和密钥都留在本机。

仓库内自有内容采用 MIT 开源许可证。
