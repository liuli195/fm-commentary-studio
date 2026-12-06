using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record CatalogVoice(string Id, string Name);

internal static class VoiceCatalogClient
{
    private const string PublicCatalog = "https://docs.volcengine.com/docs/doubao-voice/voice-list-3-0-1?lang=zh";
    internal static async Task<CatalogVoice[]> ReadAsync(HttpClient http, CancellationToken token)
    {
        try { return await ReadPublicAsync(http, token).ConfigureAwait(false); }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or FormatException)
        { return Array.Empty<CatalogVoice>(); }
    }

    private static async Task<CatalogVoice[]> ReadPublicAsync(HttpClient http, CancellationToken token)
    {
        var html = await http.GetStringAsync(PublicCatalog, token).ConfigureAwait(false);
        return Regex.Matches(html, @"<tr\b[^>]*>(.*?)</tr>", RegexOptions.IgnoreCase | RegexOptions.Singleline)
            .Select(row => Regex.Matches(row.Groups[1].Value, @"<td\b[^>]*>(.*?)</td>", RegexOptions.IgnoreCase | RegexOptions.Singleline))
            .Where(cells => cells.Count >= 3)
            .Select(cells => new CatalogVoice(CellText(cells[2]), CellText(cells[1])))
            .Where(voice => voice.Name.Length > 0 && voice.Id != "voice_type" && Regex.IsMatch(voice.Id, @"\A[A-Za-z0-9_-]+\z"))
            .DistinctBy(voice => voice.Id).ToArray();
    }

    private static string CellText(Match cell) =>
        WebUtility.HtmlDecode(Regex.Replace(cell.Groups[1].Value, "<[^>]*>", "")).Replace("\u200B", "").Trim();
}
