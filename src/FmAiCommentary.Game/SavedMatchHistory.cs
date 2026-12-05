using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FmAiCommentary;

internal sealed record SavedLeagueAppearance(int PlayerId, int ClubId, string Club, int Appearances, int? ArchiveYear = null);
internal sealed record SavedPersonIdentity(int PlayerId, string FullName, string BirthDate);
internal sealed record SavedMatchFact(string 存档日期, int 球员编号, string 球员, string 本场球队位置, int 历史球队编号,
    string 效力过的球队, int 该条历史记录的联赛出场数, int? 归档年份标记_赛季起止未核实)
{
    public string 来源 => "同一存档的已保存联赛出场履历";
    public string 资料键 => $"save/{球员编号}/{历史球队编号}/{归档年份标记_赛季起止未核实}/{该条历史记录的联赛出场数}";
}

internal sealed record SavedMatchHistory(string SavedDate, SavedLeagueAppearance[] Rows, SavedPersonIdentity[] People = null)
{
    public System.Text.Json.JsonElement? Season { get; init; }
    public System.Text.Json.JsonElement? Meetings { get; init; }
    internal static string CalendarDate(int year, int month, int day) => new DateTime(year, month, day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal int? FormerClub(int playerId, string opponent, long opponentId)
    {
        if (opponent == null || Rows == null) return null;
        var clubs = Rows.Where(row => row?.PlayerId == playerId && row.ClubId > 0 && row.Club == opponent &&
            (opponentId == 0 || row.ClubId == opponentId) && row.Appearances > 0).Select(row => row.ClubId).Distinct().Take(2).ToArray();
        return clubs.Length == 1 ? clubs[0] : null;
    }

    internal SavedMatchFact[] For(string matchDate, IReadOnlyList<MatchPlayer> roster)
    {
        if (!BackgroundScope.ValidDate(SavedDate) || !BackgroundScope.ValidDate(matchDate) ||
            string.CompareOrdinal(SavedDate, matchDate) > 0 || Rows == null) return Array.Empty<SavedMatchFact>();
        var players = roster.Where(p => p.Id > 0 && !string.IsNullOrWhiteSpace(p.Name) && p.Side is "Home" or "Away" &&
            roster.Count(row => row.Id == p.Id) == 1).ToDictionary(p => p.Id);
        return Rows.Where(row => row != null && players.ContainsKey(row.PlayerId) && row.ClubId > 0 &&
                !string.IsNullOrWhiteSpace(row.Club) && row.Appearances > 0).Distinct()
            .Select(row => new SavedMatchFact(SavedDate, row.PlayerId, players[row.PlayerId].Name, players[row.PlayerId].Side,
                row.ClubId, row.Club, row.Appearances, row.ArchiveYear)).ToArray();
    }
}
