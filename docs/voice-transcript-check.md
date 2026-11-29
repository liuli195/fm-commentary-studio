# 本机录音原文核对

新的和已有的录音继续使用插件内置的声音检查。逐字识别是可选的本机开发对照手段。`voiceTranscriptEndpoint` 默认留空，安装包无需识别程序或模型。

## 开发时手工运行

在开发环境中准备好 `faster-whisper`（本机语音识别程序）和一份已下载的多语言模型。启动时提供模型所在目录，程序只从本机目录加载模型。

```powershell
.venv/Scripts/python.exe tools/voice_transcript_local.py --model 'D:/path/to/local-model'
```

手工运行时，将本机测试配置 `config.json` 里的 `voiceTranscriptEndpoint` 设为 `http://127.0.0.1:8767/transcribe`。如果用 `--port` 改了端口，同步改地址。识别只收到录音，插件再拿结果与原文比对。仅在显式配置了识别地址时，服务未启动才会暂停新写词和配音。
