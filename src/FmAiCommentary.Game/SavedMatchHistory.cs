using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FmAiCommentary;

internal sealed record SavedLeagueAppearance(int PlayerId, int ClubId, string Club, int Appearances, int? ArchiveYear = null);
internal sealed record SavedPersonIdentity(int PlayerId, string FullName, string BirthDate);
internal sealed record SavedMatchHistory(string SavedDate, SavedLeagueAppearance[] Rows, SavedPersonIdentity[] People = null)
{
    internal static string CalendarDate(int year, int month, int day) => new DateTime(year, month, day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal int? FormerClub(int playerId, string opponent, long opponentId)
    {
        if (opponent == null || Rows == null) return null;
        var clubs = Rows.Where(row => row?.PlayerId == playerId && row.ClubId > 0 && row.Club == opponent &&
            (opponentId == 0 || row.ClubId == opponentId) && row.Appearances > 0).Select(row => row.ClubId).Distinct().Take(2).ToArray();
        return clubs.Length == 1 ? clubs[0] : null;
    }

    internal object[] For(string matchDate, (string Side, string Name) topic, IReadOnlyList<MatchPlayer> roster,
        string opponent = null, long opponentId = 0)
    {
        if (!DateTime.TryParseExact(SavedDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var saved) ||
            !DateTime.TryParseExact(matchDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var match) ||
            saved > match || string.IsNullOrWhiteSpace(topic.Name) || Rows == null)
            return Array.Empty<object>();
        var matches = roster.Where(p => p.Name == topic.Name).Take(2).ToArray();
        if (matches.Length != 1 || matches[0].Side != topic.Side || matches[0].Id <= 0 ||
            roster.Count(p => p.Id == matches[0].Id) != 1)
            return Array.Empty<object>();
        var person = matches[0];
        var former = FormerClub(person.Id, opponent, opponentId);
        return Rows.Where(r => r != null && r.PlayerId == person.Id && r.ClubId > 0 && !string.IsNullOrWhiteSpace(r.Club) && r.Appearances > 0)
            .OrderByDescending(r => r.ClubId == former).DistinctBy(r => r.ClubId).Take(3).Select(r => (object)new
            {
                来源 = "同一存档的已保存联赛出场履历", 存档日期 = SavedDate, 球员编号 = person.Id, 球员 = person.Name,
                历史球队编号 = r.ClubId, 效力过的球队 = r.Club, 该条历史记录的联赛出场数 = r.Appearances,
                归档年份标记_赛季起止未核实 = r.ArchiveYear,
            }).ToArray();
    }
}
