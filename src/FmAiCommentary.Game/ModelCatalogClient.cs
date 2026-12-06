using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record CatalogModel(string Id, string Name, string Group = null);

internal static class ModelCatalogClient
{
    internal static async Task<CatalogModel[]> ReadAsync(HttpClient http, string address, string key, CancellationToken token)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var endpoint) || endpoint.Scheme is not ("http" or "https") ||
            endpoint.UserInfo.Length > 0)
            return Array.Empty<CatalogModel>();
        var path = endpoint.AbsolutePath.TrimEnd('/');
        if (endpoint.Host.Equals("api.deepseek.com", StringComparison.OrdinalIgnoreCase))
            path = "/models";
        else
        {
            var suffix = new[] { "/chat/completions", "/responses", "/messages" }
                .FirstOrDefault(value => path.EndsWith(value, StringComparison.Ordinal));
            if (suffix == null) return Array.Empty<CatalogModel>();
            var prefix = path[..^suffix.Length];
            path = prefix.EndsWith("/v1", StringComparison.Ordinal) ? prefix + "/models" : prefix + "/v1/models";
        }
        var uri = new UriBuilder(endpoint) { Path = path, Query = "", Fragment = "" }.Uri;
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (!string.IsNullOrWhiteSpace(key)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await http.SendAsync(request, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return Array.Empty<CatalogModel>();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("data", out var rows) ||
            rows.ValueKind != JsonValueKind.Array) return Array.Empty<CatalogModel>();
        var found = new Dictionary<string, CatalogModel>(StringComparer.Ordinal);
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("id", out var idValue) ||
                idValue.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(idValue.GetString())) continue;
            var id = idValue.GetString();
            var name = row.TryGetProperty("name", out var nameValue) && nameValue.ValueKind == JsonValueKind.String
                ? nameValue.GetString() : null;
            found.TryAdd(id, new(id, string.IsNullOrWhiteSpace(name) ? id : name));
        }
        return found.Values.ToArray();
    }
}
