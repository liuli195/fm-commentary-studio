# 开发和验证

使用 Windows（视窗系统）、Git（版本管理工具）、uv（项目环境管理工具）和 .NET 10 SDK（编译工具）。在仓库根目录运行：

```powershell
uv sync --locked
uv run --locked python -m unittest discover -s tests -v
dotnet run --project tests/FmAiCommentary.AudioCheck
```

游戏外回放可用一条自己生成的 WAV（音频格式）文件，无需提供实际比赛记录：

```powershell
uv run --locked python -m src.fm_ai_commentary.replay .local/sample-kickoff.wav
```

### 重放导出的整场文字日志

从游戏解说设置导出日志后，在项目根目录运行：

```powershell
dotnet run --project tests/FmAiCommentary.AudioCheck -- --match-log-replay 'C:\诊断\比赛日志.log'
```

同一文件含多个场次时，可在文件路径后附上场次编号。输出有原场时间线、用正式选播规则重跑的时间线、差异，以及无法重算的原因。输入只需要这一份文字日志，游戏、音频和网络无需运行。旧日志可查看保留下来的时间线。已有的开球音频样例命令仍可按上段使用。

报告的 `diagnosis`（问题清单）列出重复、异常打断、延时和解说错误。每条附原句、现实时间、比赛时间和日志记录编号。已确认的条目带严重程度。待确认的条目保留判断所缺的证据。相邻台词用正文比对，明确同义的常见球场说法可以直接识别。延时以画面与首段有声的时间范围为准，只有最短可能时间超过 1 秒才确认。事实检查能核对明确的比分、进球和射门结果等说法，需结合上下文的说法留给人工看日志。

编译游戏插件需要本机已经生成游戏接口的《足球经理 27》。将示例路径换成本机游戏路径，运行：

```powershell
$env:FM27GameDir = 'D:/SteamLibrary/steamapps/common/Football Manager 27'
dotnet build src/FmAiCommentary.Game/FmAiCommentary.Game.csproj -c Release
./tests/check-game-registration.ps1 src/FmAiCommentary.Game/bin/Release/net6.0/FmAiCommentary.dll
dotnet run --project tests/FmAiCommentary.AudioCheck -- --check-game-settings src/FmAiCommentary.Game/bin/Release/net6.0/FmAiCommentary.dll
```

仓库的构建与验证入口、提交规则和本机资料存放约定见 [AGENTS.md（协作规则）](../AGENTS.md)。游戏存档、真实日志、生成的音频、个人配置和密钥留在本机。需要本仓范围内的试验材料时，放到已忽略的 `.local/`。

维护版本时，从仓库打开会话使用 `fm-release` 技能，按[发布说明](../.agents/skills/fm-release/release-guide.md)准备正式安装包和发布草稿。设计见[项目方案](plan.md)，用词见[项目术语](../GLOSSARY.md)。
