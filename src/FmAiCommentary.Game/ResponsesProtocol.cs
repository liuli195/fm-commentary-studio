using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal static class ResponsesProtocol
{
    internal static object Input(string text) => Input(new[] { text });

    internal static object Input(IEnumerable<string> messages) =>
        messages.Select(text => new { role = "user", content = new[] { new { type = "input_text", text } } }).ToArray();

    internal static async Task<(JsonElement Response, JsonElement[] Items)> ReadOutputAsync(Stream body, string mediaType,
        CancellationToken token, long maxBytes, Action<JsonElement, bool> observeResponse,
        Action observeFirstEvent = null, Action observeFirstText = null)
    {
        using var lines = new StreamReader(new LimitedResponse(body, maxBytes, token));
        string text;
        do { text = (await lines.ReadLineAsync().WaitAsync(token).ConfigureAwait(false))?.TrimStart(); }
        while (text != null && text.Length == 0);
        text ??= "";
        var streamed = text.StartsWith("data:", StringComparison.Ordinal) || text.StartsWith("event:", StringComparison.Ordinal) ||
            text.StartsWith(":", StringComparison.Ordinal) || string.Equals(mediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase);
        if (!streamed || text.StartsWith("{", StringComparison.Ordinal))
        {
            using var doc = JsonDocument.Parse(text + "\n" + await lines.ReadToEndAsync().WaitAsync(token).ConfigureAwait(false));
            var root = doc.RootElement.Clone();
            if (root.ValueKind == JsonValueKind.Object) observeResponse(root, true);
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Array)
                return (root, null);
            return (root, output.EnumerateArray().ToArray());
        }

        var done = new SortedDictionary<int, JsonElement>();
        var data = new StringBuilder();
        var line = text;
        while (true)
        {
            if (line == null || line.Length == 0)
            {
                if (data.Length > 0)
                {
                    var payload = data.ToString();
                    data.Clear();
                    if (payload == "[DONE]") break;
                    using var doc = JsonDocument.Parse(payload);
                    var frame = doc.RootElement;
                    var eventType = StringAt(frame, "type");
                    if (observeFirstEvent != null && !string.IsNullOrEmpty(eventType))
                    {
                        observeFirstEvent();
                        observeFirstEvent = null;
                    }
                    if (observeFirstText != null && eventType == "response.output_text.delta" &&
                        !string.IsNullOrWhiteSpace(StringAt(frame, "delta")))
                    {
                        observeFirstText();
                        observeFirstText = null;
                    }
                    if (frame.ValueKind == JsonValueKind.Object && frame.TryGetProperty("response", out var observed) &&
                        observed.ValueKind == JsonValueKind.Object)
                        observeResponse(observed, eventType is "response.completed" or "response.failed" or "response.incomplete");
                    switch (eventType)
                    {
                        case "response.output_item.done" when frame.TryGetProperty("output_index", out var index) &&
                            index.ValueKind == JsonValueKind.Number && index.TryGetInt32(out var slot) &&
                            slot >= 0 && frame.TryGetProperty("item", out var item):
                            done[slot] = item.Clone();
                            break;
                        case "response.completed" or "response.failed" or "response.incomplete" when frame.TryGetProperty("response", out var response):
                            var result = response.Clone();
                            if (eventType != "response." + StringAt(result, "status")) return (result, null);
                            return (result, result.TryGetProperty("output", out var items) &&
                                items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0
                                ? items.EnumerateArray().ToArray() : done.Values.ToArray());
                        case "response.failed":
                        case "response.incomplete":
                        case "error":
                            throw new JsonException("模型服务未完整返回。");
                    }
                }
                if (line == null) break;
            }
            else if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                if (data.Length != 0) data.Append('\n');
                data.Append(line.AsSpan(5).TrimStart());
            }
            line = await lines.ReadLineAsync().WaitAsync(token).ConfigureAwait(false);
        }
        throw new JsonException("模型服务未返回完成事件。");
    }

    internal static JsonElement.ArrayEnumerator ReadArray(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var item) &&
        item.ValueKind == JsonValueKind.Array ? item.EnumerateArray() : throw new JsonException($"模型回复缺少有效的 {key}。");

    internal static string StringAt(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var item) &&
        item.ValueKind == JsonValueKind.String ? item.GetString() : null;

    private sealed class LimitedResponse : Stream
    {
        private readonly Stream source;
        private readonly CancellationToken token;
        private long remaining;

        internal LimitedResponse(Stream source, long maxBytes, CancellationToken token)
        {
            this.source = source;
            this.token = token;
            remaining = maxBytes;
        }

        public override bool CanRead => true;
        public override bool CanWrite => false;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => Count(source.Read(buffer, offset, count));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Count(await source.ReadAsync(buffer, token).ConfigureAwait(false));
        private int Count(int length)
        {
            remaining -= length;
            if (remaining < 0) throw new HttpRequestException("服务回复超过允许大小。");
            return length;
        }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
