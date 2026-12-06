using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record CatalogVoice(string Id, string Name, bool Personal);

internal enum PersonalVoiceCatalogStatus { Ready, MissingCredentials, Unavailable }

internal static class VoiceCatalogClient
{
    private const string PublicCatalog = "https://docs.volcengine.com/docs/doubao-voice/voice-list-3-0-1?lang=zh";
    private const string Host = "open.volcengineapi.com";
    private const string Query = "Action=BatchListMegaTTSTrainStatus&Version=2025-05-21";
    private const string SignedHeaders = "host;x-content-sha256;x-date";

    internal static async Task<(CatalogVoice[] Voices, PersonalVoiceCatalogStatus PersonalStatus)> ReadAsync(
        HttpClient http, string project, string access, string secret, CancellationToken token)
    {
        var published = TryRead(() => ReadPublicAsync(http, token));
        var missingCredentials = string.IsNullOrWhiteSpace(access) || string.IsNullOrWhiteSpace(secret);
        var personal = missingCredentials
            ? Task.FromResult<CatalogVoice[]>(null)
            : TryRead(() => ReadPersonalAsync(http, project, access, secret, token));
        await Task.WhenAll(personal, published).ConfigureAwait(false);
        var status = missingCredentials ? PersonalVoiceCatalogStatus.MissingCredentials :
            personal.Result == null ? PersonalVoiceCatalogStatus.Unavailable : PersonalVoiceCatalogStatus.Ready;
        var voices = (personal.Result ?? Array.Empty<CatalogVoice>())
            .Concat(published.Result ?? Array.Empty<CatalogVoice>()).DistinctBy(voice => voice.Id).ToArray();
        return (voices, status);
    }

    private static async Task<CatalogVoice[]> TryRead(Func<Task<CatalogVoice[]>> read)
    {
        try { return await read().ConfigureAwait(false); }
        catch (Exception error) when (error is HttpRequestException or JsonException or OperationCanceledException or FormatException)
        { return null; }
    }

    private static async Task<CatalogVoice[]> ReadPublicAsync(HttpClient http, CancellationToken token)
    {
        var html = await http.GetStringAsync(PublicCatalog, token).ConfigureAwait(false);
        return Regex.Matches(html, @"<tr\b[^>]*>(.*?)</tr>", RegexOptions.IgnoreCase | RegexOptions.Singleline)
            .Select(row => Regex.Matches(row.Groups[1].Value, @"<td\b[^>]*>(.*?)</td>", RegexOptions.IgnoreCase | RegexOptions.Singleline))
            .Where(cells => cells.Count >= 3)
            .Select(cells => new CatalogVoice(CellText(cells[2]), CellText(cells[1]), false))
            .Where(voice => voice.Name.Length > 0 && voice.Id != "voice_type" && Regex.IsMatch(voice.Id, @"\A[A-Za-z0-9_-]+\z"))
            .ToArray();
    }

    private static string CellText(Match cell) =>
        WebUtility.HtmlDecode(Regex.Replace(cell.Groups[1].Value, "<[^>]*>", "")).Replace("\u200B", "").Trim();

    private static async Task<CatalogVoice[]> ReadPersonalAsync(HttpClient http, string project, string access, string secret, CancellationToken token)
    {
        const int pageSize = 50;
        var result = new List<CatalogVoice>();
        foreach (var state in new[] { "Success", "Active" })
        {
            for (var page = 1; ; page++)
            {
                var body = JsonSerializer.Serialize(new { ProjectName = project, State = state, PageNumber = page, PageSize = pageSize });
                using var request = SignedRequest(body, access, secret);
                using var response = await http.SendAsync(request, token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
                var root = json.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Result", out var payload))
                    throw new JsonException("The voice service did not return a project list.");
                if (root.TryGetProperty("ResponseMetadata", out var metadata) && metadata.ValueKind == JsonValueKind.Object &&
                    metadata.TryGetProperty("Error", out var error) && error.ValueKind == JsonValueKind.Object)
                    throw new JsonException("The voice service rejected the project query.");
                if (payload.ValueKind == JsonValueKind.Null) break;
                if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("Statuses", out var rows) ||
                    rows.ValueKind is not (JsonValueKind.Array or JsonValueKind.Null))
                    throw new JsonException("The voice service did not return a status list.");
                if (rows.ValueKind == JsonValueKind.Null) break;
                foreach (var row in rows.EnumerateArray())
                {
                    if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("SpeakerID", out var idValue) ||
                        idValue.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(idValue.GetString()))
                        continue;
                    if (row.TryGetProperty("State", out var rowState) && rowState.ValueKind == JsonValueKind.String &&
                        rowState.GetString() is not ("Success" or "Active"))
                        continue;
                    if (!SupportsVoice3(row)) continue;
                    var id = idValue.GetString();
                    var alias = row.TryGetProperty("Alias", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString() : null;
                    result.Add(new(id, string.IsNullOrWhiteSpace(alias) ? id : alias, true));
                }
                if (rows.GetArrayLength() < pageSize ||
                    payload.TryGetProperty("TotalCount", out var total) && total.ValueKind == JsonValueKind.Number &&
                    total.TryGetInt32(out var count) && page * pageSize >= count)
                    break;
            }
        }
        return result.ToArray();
    }

    private static bool SupportsVoice3(JsonElement row)
    {
        // The project list can omit model details for an already trained voice.
        if (!row.TryGetProperty("ModelTypeDetails", out var details) || details.ValueKind == JsonValueKind.Null) return true;
        if (details.ValueKind != JsonValueKind.Array) return false;
        if (details.GetArrayLength() == 0) return true;
        foreach (var detail in details.EnumerateArray())
        {
            if (detail.ValueKind != JsonValueKind.Object) continue;
            if (detail.TryGetProperty("ModelType", out var type) && type.ValueKind == JsonValueKind.Number &&
                type.TryGetInt32(out var version) && version == 5) return true;
            if (detail.TryGetProperty("SupportedModels", out var models) && models.ValueKind == JsonValueKind.Array &&
                models.EnumerateArray().Any(model => model.ValueKind == JsonValueKind.Object &&
                    model.TryGetProperty("Model", out var name) && name.ValueKind == JsonValueKind.String &&
                    name.GetString() is "doubao-seed-tts-3.0" or "volc.seedtts3.default"))
                return true;
        }
        return false;
    }

    private static HttpRequestMessage SignedRequest(string body, string access, string secret)
    {
        const string algorithm = "HMAC-SHA256";
        var now = DateTime.UtcNow;
        var date = now.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var day = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var scope = day + "/cn-beijing/speech_saas_prod/request";
        var digest = Hash(body);
        var canonical = $"POST\n/\n{Query}\nhost:{Host}\nx-content-sha256:{digest}\nx-date:{date}\n\n{SignedHeaders}\n{digest}";
        var signatureKey = Sign(Sign(Sign(Sign(Encoding.UTF8.GetBytes(secret), day), "cn-beijing"), "speech_saas_prod"), "request");
        var signature = Hex(Sign(signatureKey, $"{algorithm}\n{date}\n{scope}\n{Hash(canonical)}"));
        var request = new HttpRequestMessage(HttpMethod.Post, $"https://{Host}/?{Query}")
        { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation("X-Date", date);
        request.Headers.TryAddWithoutValidation("X-Content-Sha256", digest);
        request.Headers.TryAddWithoutValidation("Authorization",
            $"{algorithm} Credential={access}/{scope}, SignedHeaders={SignedHeaders}, Signature={signature}");
        return request;
    }

    private static byte[] Sign(byte[] key, string value) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(value));
    private static string Hash(string value) => Hex(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
}
