---
name: fm-release
description: 检查、打包和发布 FM AI解说员的 Windows 完整安装包。在维护者准备新版本时使用，按要求验证新装和覆盖升级。
---

# 发布 FM AI解说员

操作前阅读随插件提供的 [维护说明](../../release-guide.md)。脚本从本技能所在目录向上两级的 scripts 目录执行，并显式传入正在维护的仓库路径。两个编程助手共用脚本。

- 若用户只要求检查，用 package_windows.py 的 check 命令。它只读取源码版本和游戏依赖目录。
- 用户要求组包时，用 package_windows.py 的 build 命令。按说明检查同一个包的新装、旧版覆盖升级和文件内容。
- 先按模板写好发布说明。用户授权公开、主分支和实机验收均已核对后，才使用 publish_release.py。草稿与公开是两条命令。
