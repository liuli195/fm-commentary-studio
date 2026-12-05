# Windows 整包的加载器来源

公开安装包按维护者确认的分发授权提供下列固定加载器和引擎文件，随包保留原有许可及来源说明。下文保留早期本机验收和当时的材料核对记录。

解说插件的背景核对使用 HtmlAgilityPack（网页文字解析库）1.13.1。整包包含该库及 MIT（开源分发许可）原文，许可材料使用固定源码地址和文件校验值。[程序库下载](https://www.nuget.org/packages/HtmlAgilityPack/1.13.1) · [固定许可原文](https://github.com/zzzprojects/html-agility-pack/blob/248dea385ee4ebe16b6bb8e8ec63836029d4b780/LICENSE)

网页连接检查使用 DnsClient（网址解析库）1.8.0。系统只返回代理的代用地址时，该库可向电脑已配置的其他域名解析服务器核对公开地址。整包保留 Apache 2.0（开源分发许可）原文。[程序库下载](https://www.nuget.org/packages/DnsClient/1.8.0) · [固定许可原文](https://github.com/MichaCo/DnsClient.NET/blob/f1e7ca33d713dc3bc70e7b3664aa3a2b6c090d5d/LICENSE)

本机验收包使用 BepInEx（游戏插件加载器）Windows 64 位构建 791。打包程序固定核对原压缩包的 SHA-256（文件内容校验值）`bb1c510909b69522733791f3a0817a487379a52da6468a492f1c9c19b3ec6f9a`。包内的官方文件原样保留。 [官方构建](https://builds.bepinex.dev/projects/bepinex_be/791/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.791%2Bb782da4.zip)

| 组件 | 版本与核对结果 |
| --- | --- |
| BepInEx 本体 | 4 个程序文件的版本信息指向构建 791 的固定提交。已下载对应源码和 LGPL 2.1（开源分发许可）原文。 [固定源码](https://github.com/BepInEx/BepInEx/tree/b782da4ac54e1072d2857f4a2f77c80c3ef08005) |
| .NET（程序运行环境） | 187 个文件与加载器构建脚本引用的 6.0.7 发布件逐个一致。已取得对应版本的许可和第三方声明。 [运行环境发布件](https://github.com/BepInEx/dotnet-runtime/releases/tag/6.0.7) |
| UnityDoorstop 和 Dobby（加载器的两项底层组件） | 包内两个文件分别与 4.6.0、1.0.5 的官方发布件内容一致。已取得许可原文和固定源码地址。 [UnityDoorstop](https://github.com/NeighTools/UnityDoorstop/tree/1c3ece1f1e6c20f4aa74d5402baabf8a0098d282) · [Dobby](https://github.com/BepInEx/Dobby/tree/888d971214900374edbca6206fad6ded8a2c1311) |
| 游戏接口工具和其他程序库 | 22 个程序文件与各维护者通过 NuGet（程序库下载服务）发布的对应版本内容一致。已取得 Il2CppInterop 1.5.3 的对应源码和 LGPL 3.0（开源分发许可）原文，也已保存 Capstone 的工具库和底层组件各自的许可。 [Il2CppInterop 固定源码](https://github.com/BepInEx/Il2CppInterop/tree/dbda1cb353b0f4253345dc45136d170b9e50a5a0) · [Capstone 工具库固定源码](https://github.com/ds5678/Capstone.NET/tree/b90e380c14e857865c94a355954236e678bd557c) |
| Cpp2IL 和 Disarm（加载游戏接口用的工具） | 已用程序文件的版本信息找到 5 个文件对应的两份固定源码及许可。上游下载服务拒绝直接下载对应的二进制包，这 5 个文件仍缺原包的逐文件对照。 [Cpp2IL 固定源码](https://github.com/SamboyCoding/Cpp2IL/tree/558ddd98642010897d54316b51fbaa7889fda093) · [Disarm 固定源码](https://github.com/SamboyCoding/Disarm/tree/8574010015c8c56bb7faad7e407c50b0abe9cc72) |

验收包的 `ThirdParty`（第三方材料目录）提供 20 份许可及声明，以及 UnityDoorstop 的固定版本源码。打包工具按固定来源逐份校验。另两个官方源码压缩包已在本机核对，其中带有预编译的游戏引擎或接口文件。验收包仅列出这两份源码的固定地址，正式分发前仍需落实对应源码的交付方式。当前验收包仅用于本机验证。

## 干净首启的下载核对

本机《足球经理 27》27.1.1 对应的 Unity（游戏引擎）版本为 6000.3.18。从加载器官方地址取得 3,043,015 字节、78 个条目的压缩包，内容与本机现有加载器缓存完全一致。当前仅在本机验收包预放这份官方压缩包。固定版本的加载器在相同路径已有对应压缩包时直接使用本地文件。 [加载器下载逻辑](https://github.com/BepInEx/BepInEx/blob/b782da4ac54e1072d2857f4a2f77c80c3ef08005/Runtimes/Unity/BepInEx.Unity.IL2CPP/Il2CppInteropManager.cs)

本机参考插件 0.99.0 完整包带了同一份引擎基础压缩包，内容与下载站取得的文件完全一致。它在启动时仍在本机生成游戏接口文件。参考包还预先关闭了加载器的命令行窗口。

2026 年 11 月 26 日用预放引擎文件的验收包做干净首启。加载日志直接记录从安装包摆放的位置解压，没有下载步骤，启动前后的基础压缩包校验值和修改时间一致。游戏在本机生成了 179 个接口文件，加载器完成启动，插件写入加载及读档记录。用户确认启动时没有黑窗口，按 F8（设置快捷键）能打开设置，插件日志也记录了面板成功打开。用的是空白配音和写词配置，未调用在线模型。

本次启动有一条游戏引擎接口库的注册报错。固定版本源码显示，这条日志来自查找游戏原生类型时找不到插件自己的程序文件。同一次启动随后明确记录了解说组件注册成功、加载器启动完成和插件识别存档。报错未阻止已经核实的加载与读档。 [查找类型的日志](https://github.com/BepInEx/Il2CppInterop/blob/dbda1cb353b0f4253345dc45136d170b9e50a5a0/Il2CppInterop.Runtime/IL2CPP.cs#L53-L62) · [组件注册成功的日志](https://github.com/BepInEx/Il2CppInterop/blob/dbda1cb353b0f4253345dc45136d170b9e50a5a0/Il2CppInterop.Runtime/Injection/ClassInjector.cs#L520-L527)

打底生成沿用第 03 票的实机空库记录：游戏自动生成 89 条、复用 0 条，89 个文件均可解码。第 03 票第二次启动和第 04 票离线比赛均确认复用了全部 89 条，第 04 票记录在线请求 0 次。第 05 票基于第 04 票最终提交打包，游戏插件只变更发布编译时的调试文件设置。首启检查沿用上述实机证据，整包播放仍可用已有录音进行零费用对照。 [空库生成](../myspec/changes/fm-ai-commentary-mvp/issues/03-names.md#L73) · [重启复用](../myspec/changes/fm-ai-commentary-mvp/issues/03-names.md#L92) · [第 04 票实机](../myspec/changes/fm-ai-commentary-mvp/issues/04-adaptive-library.md#L79)

以下为旧版整包的历史试听记录。当前版本每次固定解说只选一条完整录音。旧版整包播放对照的本机材料已备齐。复制的 251 个录音文件逐个核对内容，正式读取代码成功读取 89 条打底，并用现有文件验证了 5 个球员名与射门台词的拼接。相隔 0.5 秒的同句被拦截，相隔 1.1 秒的同句可选用。个人音色设置和这些录音只用于本机离线对照，安装压缩包仍使用空白配置。

第 05 票离线整包复测完成首场：89 条打底全部复用，无需打开设置。带名称的赛前介绍、开球、点名、中场和终场都实际开播，终场保存了 1 场统计。原版用同一份记录算出 25 类、73 条，另有 5 类超过场均目标却返回补 0 条。原因是预测只试到该类单场最多实播次数，达到此数量仍超过目标便返回 0。修复后用同一记录预测 30 类、184 条。184 条为单场样本下的预测，实际未生成；跨场换新需要更多比赛记录。 [补录修复记录](../myspec/changes/fm-ai-commentary-mvp/issues/04-adaptive-library.md#L13)

BepInEx 下载站说明这批文件取自 Unity Editor（游戏引擎编辑器）。固定版本的加载器代码将该压缩包用于生成游戏接口。2026 年 11 月 27 日复核压缩包，78 项均为程序库，未发现随包许可文件；下载页也未列出再分发条款。Unity 软件条款第 2.2 节允许在符合条件的情况下把运行文件作为自己项目的组成部分分发。现有证据支持本机免下载首启，仍不足以确认可以把这份基础压缩包随 FM 解说插件公开分发。 [BepInEx 文件来源](https://unity.bepinex.dev/) · [固定版本加载代码](https://github.com/BepInEx/BepInEx/blob/b782da4ac54e1072d2857f4a2f77c80c3ef08005/Runtimes/Unity/BepInEx.Unity.IL2CPP/Il2CppInteropManager.cs) · [Unity 软件条款](https://unity.com/legal/editor-terms-of-service/software)

首启过程中游戏本身报告多个界面或比赛资源的校验错误。截图中的两份比赛资源文件修改时间早于本次测试。测试只换装了加载器和插件目录，未改这些资源。尚未找到早于本次测试的同类日志，因此未确定根因。测试结束后已还原原插件环境，并核对全部 6 份存档。
