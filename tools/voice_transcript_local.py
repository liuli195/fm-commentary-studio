"""Run the commentary plugin's speech recognition on this computer only."""

import argparse
import ctypes
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import io
import json
import os
from pathlib import Path
import threading
import wave


def simplified_chinese(text):
    if not text or os.name != "nt":
        return text
    # The Windows language tables handle traditional spelling without modifying pronunciation.
    buffer = ctypes.create_unicode_buffer(len(text) * 2 + 2)
    written = ctypes.windll.kernel32.LCMapStringEx(
        "zh-CN", 0x02000000, text, -1, buffer, len(buffer), None, None, 0,
    )
    return buffer.value if written else text


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", type=Path, required=True, help="Path to an already installed multilingual Whisper model")
    parser.add_argument("--port", type=int, default=8767)
    args = parser.parse_args()
    if not (args.model / "model.bin").is_file() or not (args.model / "tokenizer.json").is_file():
        parser.error("Provide a local model directory with model.bin and tokenizer.json.")
    os.environ["HF_HUB_OFFLINE"] = "1"
    from faster_whisper import WhisperModel
    import numpy as np

    model = WhisperModel(str(args.model.resolve()), device="cpu", compute_type="int8", cpu_threads=2, local_files_only=True)
    model_lock = threading.Lock()

    class Handler(BaseHTTPRequestHandler):
        def log_message(self, format, *args):
            # Do not put player names, audio, or request content into service logs.
            pass

        def respond(self, status, payload):
            body = json.dumps(payload, ensure_ascii=False).encode("utf-8")
            self.send_response(status)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def do_GET(self):
            if self.path == "/health":
                self.respond(200, {"ready": True})
            else:
                self.respond(404, {})

        def do_POST(self):
            if self.path != "/transcribe":
                self.respond(404, {})
                return
            try:
                length = int(self.headers.get("Content-Length", "0"))
                if not 0 < length <= 4 * 1024 * 1024:
                    raise ValueError("invalid request size")
                with wave.open(io.BytesIO(self.rfile.read(length)), "rb") as audio:
                    if audio.getnchannels() != 1 or audio.getsampwidth() != 2:
                        raise ValueError("expected 16-bit mono PCM")
                    samples = np.frombuffer(audio.readframes(audio.getnframes()), dtype="<i2")
                    step = audio.getframerate() / 16000
                    if len(samples) == 0:
                        raise ValueError("empty recording")
                signal = np.interp(np.arange(0, len(samples), step), np.arange(len(samples)), samples)
                signal = signal.astype(np.float32) / 32768
            except (ValueError, EOFError, wave.Error):
                self.respond(400, {})
                return
            try:
                # The requested words are withheld so the recognizer cannot copy them into the result.
                with model_lock:
                    parts, _ = model.transcribe(signal, language="zh", beam_size=3, temperature=0,
                                                condition_on_previous_text=False, without_timestamps=True)
                    text = "".join(part.text for part in parts).strip()
            except (RuntimeError, ValueError):
                self.respond(503, {})
                return
            self.respond(200, {"text": simplified_chinese(text)})

    with ThreadingHTTPServer(("127.0.0.1", args.port), Handler) as server:
        print(f"本机录音核对服务已就绪，端口 {server.server_port}。", flush=True)
        server.serve_forever()


if __name__ == "__main__":
    main()
