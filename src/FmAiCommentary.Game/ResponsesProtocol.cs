using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace FmAiCommentary;

internal static class ResponsesProtocol
{
    internal static object Input(string text) =>
        new[] { new { role = "user", content = new[] { new { type = "input_text", text } } } };

    internal static (JsonElement Response, JsonElement[] Items) ReadOutput(string body, string mediaType)
    {
        var text = body.TrimStart().TrimStart('\uFEFF').TrimStart();
        var streamed = text.StartsWith("data:", StringComparison.Ordinal) || text.StartsWith("event:", StringComparison.Ordinal) ||
            text.StartsWith(":", StringComparison.Ordinal) || string.Equals(mediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase);
        if (!streamed || text.StartsWith("{", StringComparison.Ordinal))
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement.Clone();
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Array)
                return (root, null);
            return (root, output.EnumerateArray().ToArray());
        }

        var done = new SortedDictionary<int, JsonElement>();
        var data = new StringBuilder();
        using var lines = new StringReader(text);
        while (true)
        {
            var line = lines.ReadLine();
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
                    switch (eventType)
                    {
                        case "response.output_item.done" when frame.TryGetProperty("output_index", out var index) &&
                            index.TryGetInt32(out var slot) && slot >= 0 && frame.TryGetProperty("item", out var item):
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
        }
        throw new JsonException("模型服务未返回完成事件。");
    }

    private static string StringAt(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var item) &&
        item.ValueKind == JsonValueKind.String ? item.GetString() : null;
}
