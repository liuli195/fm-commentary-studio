# FM AI解说员安装说明

本包用于 Windows 64 位版《足球经理 27》27.1.1 的整包验收。包里带有 BepInEx（游戏插件加载器）。玩家不需要安装 Python（编程运行环境）或编译工具。

**验收状态** 本机安装、录音复用和离线检查已有验证记录。最终版的在线流式播放、跨场换新实播和真实服务下的空库首启尚未完成验收。本包仅用于本机测试。

## 安装和使用

1. 退出游戏。在 Steam（游戏平台）的游戏属性里打开「浏览本地文件」，定位到含 `fm.exe`（游戏启动程序）的目录。
2. 已装其他解说时，按旧插件说明停用，或把已确认的旧解说目录移到游戏目录外备份。只启用一个解说插件。
3. 首次安装时将压缩包内容解压到游戏目录，确保 `BepInEx` 在 `fm.exe` 旁边。若已有本包所用的 791 版加载器，复制 `BepInEx/plugins/FM-AI-Commentary` 和 `BepInEx/unity-libs/6000.3.18.zip` 到对应位置。已有 `BepInEx/config/BepInEx.cfg` 时，只把其中的 `[Logging.Console]` 下的 `Enabled` 改为 `false`，把 `[Logging.Disk]` 下的 `Enabled` 改为 `true`。没有该配置时就复制包内配置。更新本插件时，保留已有的 `config.json` 和录音目录。
4. 打开 `BepInEx/plugins/FM-AI-Commentary/config.json`（插件配置文件）。在 `voiceProfiles`（配音设置列表）中给豆包语音合成 3.0 填音色编号 `voice` 和密钥 `apiKey`。把 `activeVoiceProfile`（当前配音编号）设为样例的 `voice-primary`，或启动游戏后按 F8 选择该配音设置。
5. 如果要启用自动写词和补录，在 `textModels`（写词设置列表）中填完整接口地址 `endpoint`、模型名 `model` 和密钥 `apiKey`。把 `activeTextModel`（当前写词编号）设为样例的 `text-primary`，或在游戏内按 F8 选择。
6. 正常启动游戏。本机验收包已带对应版本的 Unity（游戏引擎）基础文件。首次启动会使用包内文件在本机生成游戏接口，可能比平时慢。命令行窗口默认关闭。若启动一直未完成，查看 `BepInEx/LogOutput.log`（加载器运行日志）。配置有效后，插件自动准备打底语音。之后进比赛即可自动播报。F8 可查看准备进度和当前设置。 [加载器首次启动说明](https://docs.bepinex.dev/master/articles/user_guide/installation/unity_il2cpp.html)

安装包带提示词和场景清单。选择写词模型与音色后，首次启动自动写出 89 条固定文稿并配音，已有合格录音可复用。比赛事件播放固定录音，射门只播结果。战术解说根据当场数据实时写词和配音。设置菜单显示固定文稿和录音的准备进度。在线生成按所选服务计费。

每次固定解说只播一个完整文件。例如，补时三分钟时，优先播已有的“三分钟”补时整句；没有时，选适用的通用补时整句。升级前单独录的姓名或数字可以留在原处，插件会跳过这些小段。

升级时保留配置、录音目录和已生成的文稿。选用原音色和默认风格时，旧库没有文稿也可复用已有打底录音。完整旧库只需补录通用扑救一句，重启后会重新读取原录音和新补的句子。修改解说风格时，程序为该风格保存自己的文稿和录音；只换音色可沿用文稿。新录音准备期间，已识别的上一套可用录音可继续播放。

保存录音就绪记录失败时，已准备好的录音可以继续播放。程序每隔 30 秒重试，最多尝试三次。


## 本机文件

- `config.json` 保存个人设置和密钥，分享配置前请去掉密钥。
- `routineCommentaryIntervalSeconds` 是日常解说最短间隔，默认 18 秒。`stateOfPlayIntervalSeconds` 是走势解说最短间隔，也控制两次战术分析请求的最短间隔，默认 25 秒。旧配置可在最外层手动添加这两项，数值支持小数，填 0 取消对应的最短等待。保存后重新打开 F8 设置面板，或重启游戏，即可生效。
- `voice-cache` 保存已生成的打底和通用变体录音。旧版本的名称录音可留作备份。
- `starter-drafts` 保存按解说风格生成的固定打底文稿。此前版本的 `live-lines.json` 可保留。
- `repetition-history` 保存同一音色录音库跨存档共用的重复统计。
- `probe.log` 保存本机播报日志，默认上限 10 MB（兆字节）。

停用解说时，先退出游戏，再把 `BepInEx/plugins/FM-AI-Commentary` 移到游戏目录外。这个目录也包含个人配置和已生成录音，建议保留备份。其他插件可以继续使用加载器。

## 加载器来源

此验收包使用 [BepInEx 官方 Windows 64 位构建 791](https://builds.bepinex.dev/projects/bepinex_be/791/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.791%2Bb782da4.zip)。[对应源码和许可证](https://github.com/BepInEx/BepInEx/tree/b782da4ac54e1072d2857f4a2f77c80c3ef08005)。

验收包的 `ThirdParty`（第三方材料目录）含来源表、许可原文和已取得的固定版本源码。当前仅用于本机测试，正式分发前仍需完成许可审查。
