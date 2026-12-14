# FM AI解说员

给《足球经理 27》加上中文比赛解说。

- **智能解说，看着比赛现写现说。** 解说员会结合比分、比赛走势和刚发生的场面进行解说并进行战术分析。
- **成本可控，解说丰富度和成本更平衡：** 第一次配好服务后，插件会先把部分场面会用到的解说固定录下来。以后遇到同类场面，就从录好的几句里挑一句来播。播放已有录音时，这一句就不用再花钱生成。
- **解说音色可选，也能自定义。** 你可以选豆包的官方音色，也可以用文字描述设计一个新声音，或上传自己的录音来复刻音色。在游戏里按 **F8**，就能换声音、改解说风格，也能切换已保存的写词设置。

## 比赛片段试听

[观看比赛实录｜瓦伦西亚对巴塞罗那 · 中文实时解说（2 分 24 秒）](https://liuli195.github.io/fm-commentary-studio/media/FM27-preview-v5.mp4)

## 踢一场大概多少钱？

**插件完全免费，以下费用由模型服务商收取。**

按最近 8 场完整比赛的实际用量估算：

| 解说模式 | 平均每场费用 |
|---|---:|
| 开启智能解说（默认） | 约 0.12～0.14 元 |
| 关闭智能解说 | 约 0.05～0.07 元 |

**关闭智能解说，预计每场可节省 50%～60% 的费用。** 关闭后仍保留固定解说和球员点名，但不再生成赛前介绍、战术分析和精彩镜头点评。

在游戏中按 **F8 → 解说配置 → 智能解说**，即可切换。通过 **F8 → 用量统计** 可以查看自己的场均用量和每场明细。

以上费用按 DeepSeek-V4.1-Flash（写词模型）和 Doubao-Seed-TTS-3.0（配音模型）估算。首次准备录音、主动重录和测试连接会另外产生用量，实际费用以服务商账单为准。

[写词服务价格](https://api-docs.deepseek.com/zh-cn/quick_start/pricing/) · [配音服务价格](https://d.youth.cn/newtech/202612/t20261201_16992660.htm)

## 第一步：下载和安装

**建议使用 Windows 11（64 位视窗系统）。** 《足球经理 27》的官方最低要求是更新齐全的 Windows 10 或 11（64 位视窗系统）。解说插件目前在 Windows 11 上验证过，Windows 10 还没有实测。具体游戏版本见下载页。 [游戏官方系统要求](https://store.steampowered.com/app/4530370/Football_Manager_27/#sysreq)

1. 退出游戏，下载文件名以 `-win-x64.zip` 结尾的完整安装包。 [下载最新版](https://github.com/liuli195/fm-commentary-studio/releases/latest)
2. 在 Steam（游戏平台）里打开游戏的「管理 → 浏览本地文件」，找到含 `fm.exe`（游戏启动程序）的目录。如果装了其他解说插件，先按它的说明停用。
3. 把包里的文件解压到这个目录，让 `BepInEx`（游戏插件加载目录）和 `fm.exe` 放在一起。启动游戏，按 **F8** 打开「模型配置」。 [详细安装说明](https://github.com/liuli195/fm-commentary-studio/blob/main/docs/install-windows.md)

## 第二步：开通写词服务

以 DeepSeek-V4.1-Flash（写解说词的模型）为例。先登录 DeepSeek 开放平台，查看账户余额，**余额不足就先充值**。有赠送余额时可以先用。然后创建一把访问密钥，回游戏的「模型配置」填这四项。 [DeepSeek 开放平台](https://platform.deepseek.com/) · [余额与扣费说明](https://api-docs.deepseek.com/zh-cn/quick_start/pricing/#扣费规则)

| 游戏里的选项 | 填什么 |
|---|---|
| 服务地址 | `https://api.deepseek.com/chat/completions` |
| 模型名称 | `deepseek-flash` |
| 接口类型 | 「OpenAI（聊天接口）」 |
| 访问密钥 | 刚创建的 DeepSeek 密钥 |

填完点写词这边的「测试连接」。已经有其他写词服务的玩家，可以用自己账号里的地址、模型名称和密钥。 [DeepSeek 官方填写示例](https://api-docs.deepseek.com/zh-cn/) · [其他服务的填写方法](https://github.com/liuli195/fm-commentary-studio/blob/main/docs/install-windows.md)

## 第三步：注册豆包语音，拿到配音密钥

1. 打开豆包语音控制台，注册或登录火山引擎账号。新账号按提示完成实名认证。 [豆包语音控制台](https://console.volcengine.com/speech/new/)
2. 选「默认项目」，到「开通管理」开通「Doubao-Seed-TTS-3.0」。新用户有 2 万个免费计费字符试用。**按每场用满默认的 1,000 个实时配音字符算，约够 20 场。** 首次进游戏初始化也会用掉一部分额度，实际能听几场看剩余额度。** [开通与计费说明](https://docs.volcengine.com/docs/doubao-voice/quick-start-new-console?lang=zh) · [火山引擎充值说明](https://docs.volcengine.com/docs/billing-center/top-up?lang=en)
3. 在同一个项目里打开「API Key 管理」（配音密钥管理），复制已有密钥，或创建一把新的。回游戏，把它填进「配音密钥」。 [默认项目的密钥管理页](https://console.volcengine.com/speech/new/setting/apikeys?projectName=default)
4. 在游戏里的「解说音色」选择一个声音。点配音这边的「测试连接」。写词和配音都通过后，点「保存设置」。等开球、进球、扑救等场面用的录音准备好，就可以进比赛听解说了。

### 用自己设计或复刻的声音解说

1. **先在豆包做音色。** 想设计一个新声音，用「音色设计」描述你想要的声线，比如“声音沉稳，进球时有激情的中文解说员”。想复刻自己的声音，用「声音复刻」录一段或上传录音。做好后，复制可用于Doubao-Seed-TTS-3.0 的音色编号。 [豆包音色设计](https://docs.volcengine.com/docs/doubao-voice/seed-tts-3-0-voice-design-api?lang=en) · [豆包声音复刻](https://docs.volcengine.com/docs/doubao-voice/seed-tts-3-0-voice-cloning-register?lang=zh)
2. **再到游戏里选这个声音。** 按 **F8 → 模型配置 → 解说音色**，粘贴编号，点「添加我的音色」，再从「我的音色」选中它。配音密钥用创建音色的同一个豆包项目里的密钥。点「测试连接」，通过后点「保存设置」。

## 从旧版升级

先退出游戏，备份原来的解说目录，再把新版完整包解压到同一个游戏目录，按提示覆盖程序文件。原有设置、文稿、录音和用量记录可以继续使用。改过加载器设置的玩家，先按说明备份。 [详细升级说明](https://github.com/liuli195/fm-commentary-studio/blob/main/docs/install-windows.md#升级)

[安装和排查](https://github.com/liuli195/fm-commentary-studio/blob/main/docs/install-windows.md) · [反馈问题](https://github.com/liuli195/fm-commentary-studio/issues) · [开发说明](https://github.com/liuli195/fm-commentary-studio/blob/main/docs/development.md) · [项目许可证](https://github.com/liuli195/fm-commentary-studio/blob/main/LICENSE)
