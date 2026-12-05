# 维护者发布说明

开发通过门禁二、合并并清理完毕后，单独启动发布流程。从已同步且干净的主分支打包。脚本需要 Python 3.12（编程运行环境）、.NET 10 SDK（编译工具）和本机已生成游戏接口的《足球经理 27》。维护机器须允许 Windows PowerShell（系统命令工具）执行本仓的版本检查脚本。公开发布另需登录 gh（代码托管命令行工具）。以下路径按本机环境替换。

## 两种编程助手

- Claude Code（编程助手）可在仓库根目录运行 `claude --plugin-dir ./plugins/fm-commentary-release`，随后调用 `/fm-commentary-release:fm-release`。仓库也提供 Claude 插件市场清单。
- Codex（编程助手）可在插件页添加本仓库的插件市场，安装「FM AI解说员」市场中的 `fm-commentary-release`，在会话选用 `fm-release` 技能。命令行入口是 `codex plugin marketplace add .` 和 `codex plugin add fm-commentary-release@fm-commentary-studio`。
- 助手调用时使用插件自身路径下的脚本，并将目标仓库路径传给 `--repo`。

## 打包并自动查包

1. 核对主分支上的游戏插件版本和依赖锁定文件。版本用三段数字。兼容修复升末位，新增兼容功能升中位，稳定版出现不兼容变更时升首位。需要改版本时，在开发收尾前完成。
2. 准备[固定版本加载器](https://builds.bepinex.dev/projects/bepinex_be/791/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.791%2Bb782da4.zip)和[游戏引擎基础文件](https://unity.bepinex.dev/libraries/6000.3.18.zip)。构建脚本按随包清单验证材料。

```powershell
uv sync --locked
$gameDir = 'D:/SteamLibrary/steamapps/common/Football Manager 27'
$pack = 'plugins/fm-commentary-release/scripts/package_windows.py'
uv run --locked python $pack check --repo . --game-dir $gameDir
uv run --locked python $pack build --repo . --game-dir $gameDir `
  --loader .local/bepinex-791-win-x64.zip --unity-libs .local/6000.3.18.zip `
  --materials .local/release-materials --fetch-materials --output-dir .local/release
```

构建同时生成安装包和同名的 `.build.json`（本机校验记录）。保留这两份文件。已有全部材料时可去掉 `--fetch-materials`。

用下面的命令自动核对版本、来源、必需文件和压缩包是否完好。把示例版本替换成本次发布的版本。

```powershell
$publish = 'plugins/fm-commentary-release/scripts/publish_release.py'
$version = '<本次版本>'
$asset = ".local/release/FM-AI-Commentary-v${version}-win-x64.zip"
$record = [IO.Path]::ChangeExtension($asset, '.build.json')
$packageHash = (Get-Content -Raw -LiteralPath $record | ConvertFrom-Json).sha256
uv run --locked python $publish verify --repo . --asset $asset --accepted-sha256 $packageHash
```

常规发布自动查包通过即可。只有改了安装、加载器或升级方式，才用这份包实测受影响的操作。安装或加载器变更时检查游戏能启动并打开 F8（解说设置快捷键）。升级方式变更时检查旧版覆盖后，设置、录音和文稿仍可用。

## 上传草稿和公开

自动查包和本次需要的实测都通过后，用[发布说明模板](release-notes-template.md)写本次功能、修复、支持版本及安装升级说明。项目已有 [0.2.0 发布说明](../../docs/releases/0.2.0.md)可参考。上传刚才检查通过的同一份包。

```powershell
uv run --locked python $publish draft --repo . --asset $asset --accepted-sha256 $packageHash --notes .local/release-notes.md
```

核对发布草稿的版本、提交、说明和下载件。授权公开后执行：

```powershell
uv run --locked python $publish publish --repo . --asset $asset --accepted-sha256 $packageHash --notes .local/release-notes.md
```

草稿上传中断时，先核对远端草稿，再用同一包和说明重试。如果脚本发现上传失败留下的同名空附件，核实后在 draft（草稿）命令加 `--retry-empty-upload`，只清除该空附件后重新上传。遇到同版不同提交或其他附件校验不一致时，脚本会停止。
