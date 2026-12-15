using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FmAiCommentary;

internal sealed partial class TacticalCommentary
{
    // 只整理游戏资料。台词、球员姓名、球队专名和用户设置不做文本替换。
    private static class WritingFacts
    {
        internal static void Prepare(JsonObject data, PlayerIdentity[] players, CommentaryCue confirmed, string home, string away)
        {
            data["球员"] = JsonSerializer.SerializeToNode(players, readably);
            var clock = (int)data["当前时间刻"];
            var phase = (string)data["比赛阶段"];
            var regularEnd = phase switch { "上半场" => 45, "下半场" => 90, "加时上半场" => 105, "加时下半场" => 120, _ => 0 };
            data["当前比赛分钟"] = regularEnd > 0 ? clock / 250 + 1 : (int?)null;
            data["本阶段补时已过"] = regularEnd > 0 && clock > regularEnd * 250 ? MatchTime(clock - regularEnd * 250) : null;
            var focus = data["本次确认镜头"]?.AsObject();
            var focusCode = (string)focus?["事件"];
            if (focus != null)
            {
                focus["球队"] = EventTeam((string)focus["球队"], home, away);
                focus["比赛时间"] = MatchTime((int)focus["时间刻"]);
                focus["事件"] = focusCode != null && Rules.TryGetValue(focusCode, out var rule) ? rule.Action : "未确认动作";
            }
            foreach (var item in data["精彩画面观察"].AsArray())
            {
                var row = item.AsObject();
                var code = (string)row["事件"];
                var action = (string)row["动作"];
                row["事件"] = action ?? "未确认动作";
                var team = (string)row["球队"];
                var role = (string)row["球队角色"];
                if (team != null && (role is "射门方" or "扑救方" || code is "EventBlockShot" or "EventBlockShotHeader" or
                    "EventClearedOffLine" or "EventBlockedOnLine"))
                {
                    var other = team == EventTeam("Home", home, away)
                        ? EventTeam("Away", home, away) : EventTeam("Home", home, away);
                    row["射门方"] = role == "射门方" ? team : other;
                    row["防守方"] = role == "射门方" ? other : team;
                }
                if (focus != null && code == focusCode && (int)row["时间刻"] == (int)focus["时间刻"] &&
                    team == (string)focus["球队"] && confirmed.SignalIndex >= 0 &&
                    (int?)row["事件编号"] == confirmed.SignalIndex)
                    foreach (var key in new[] { "事件", "球队角色", "动作", "结果", "射门方", "防守方" })
                        focus[key] = (string)row[key];
            }
            foreach (var trend in data["已观察到的阶段走势"].AsArray())
                trend["走势"] = Trend((string)trend["走势"]);
            foreach (var sample in data["分段球队统计"].AsArray()) Board(sample, home, away);
            Board(data["完整统计看板"], home, away);
            Board(data["较早的统计看板"], home, away);
            if (data["赛前资料"] is JsonObject intro)
            {
                foreach (var player in intro["首发名单"].AsArray())
                    player["球队"] = EventTeam((string)player["球队"], home, away);
                intro["天气"] = (string)intro["天气"] switch
                {
                    "Dry" => "干燥", "Wet" => "潮湿", "Shower" => "阵雨", "Rain" => "下雨",
                    "Drizzle" => "毛毛雨", "DownPour" => "大雨", "LightSnow" => "小雪", "HeavySnow" => "大雪",
                    _ => null
                };
                if (intro["比赛背景"]?["本赛季各项赛事合计"] is JsonArray season)
                    foreach (var line in season)
                        foreach (var (key, label) in SeasonFields)
                            if (line.AsObject().Remove(key, out var value)) line[label] = value;
            }
            data["资料说明"] = "时间为比赛分秒，当前分钟为进行中的第几分钟。总比分按主队、客队排列。统计截至各自采样时间，后续动作不自行累加。已播台词仅供衔接，事实以游戏为准。";
        }

        private static readonly (string Key, string Label)[] SeasonFields =
        {
            ("PlayerId", "球员编号"), ("TeamId", "球队编号"), ("Goals", "进球数"), ("Assists", "助攻数"),
            ("Appearances", "出场次数"), ("Starts", "首发次数"), ("Subs", "替补出场次数"), ("AverageRating", "平均评分")
        };

        private static void Board(JsonNode sample, string home, string away)
        {
            if (sample == null) return;
            sample["采样比赛时间"] = MatchTime((int)sample["采样时间刻"]);
            foreach (var side in new[] { "主队", "客队" })
            {
                if (sample[side] is not JsonObject values) continue;
                var fields = new JsonObject();
                foreach (var pair in values)
                {
                    var label = Statistic(pair.Key);
                    // 未识别的动态字段保留在原始诊断，不把不明数字猜作已知统计。
                    if (label != null) fields[label] = pair.Value?.GetValue<double>();
                    else
                    {
                        var unknown = fields["未确认统计（项目和单位未知）"] as JsonArray;
                        if (unknown == null) fields["未确认统计（项目和单位未知）"] = unknown = new JsonArray();
                        unknown.Add(pair.Value?.GetValue<double>());
                    }
                }
                sample[side] = fields;
            }
            foreach (var player in sample["本场球员评分"]?.AsArray() ?? new JsonArray())
                player["球队"] = EventTeam((string)player["球队"], home, away);
        }

        private static string Statistic(string key) => key switch
        {
            "TotalPossession" or "控球率" => "控球率（%）",
            "TotalShots" or "射门" or "shots" => "射门（次）",
            "ShotsOnTarget" or "射正" => "射正（次）",
            "ExpectedGoals" or "预期进球" => "预期进球",
            "PassCompleted" or "成功传球" => "成功传球（次）",
            "PassCompletionPercentage" or "传球成功率" => "传球成功率（%）",
            "YellowCards" => "黄牌（张）", "RedCards" => "红牌（张）",
            "Corners" => "角球（个）", "FoulsMade" => "犯规（次）",
            "TackleCompleted" => "成功抢断（次）", "Offsides" => "越位（次）",
            "ShotsOffTarget" => "射偏（次）", "ShotsBlocked" => "射门被挡（次）",
            "ShotsWoodwork" => "击中门框（次）", "ClearCutChances" => "绝佳机会（次）",
            "HalfChances" => "一般机会（次）", "Saves" => "扑救（次）", "Interceptions" => "拦截（次）",
            "PassAttempted" => "尝试传球（次）", "TackleAttempted" => "尝试抢断（次）",
            "CrossCompleted" => "成功传中（次）", "CrossAttempted" => "尝试传中（次）",
            "DistanceRan" => "跑动距离（单位未确认）",
            _ => null
        };

        private static string Trend(string scene) => scene switch
        {
            "PassingSequence" => "连续传球", "QuietSpell" => "场面平静", "ChasingEqualiser" => "争取扳平",
            "SustainedPressure" => "持续施压", "OpenMatch" => "场面开放", "EndToEnd" => "双方交替进攻",
            "RepeatedChances" => "连续创造机会", "ProtectingLead" => "守住领先", "LateSiege" => "尾声围攻",
            "ResponseAfterConceding" => "失球后的回应", "MomentumShift" => "场上形势变化",
            "SittingBack" => "回收防守", "SlowTempo" => "节奏放缓", "HalfControl" => "半场占优",
            "BrilliantFirstHalfHome" or "BrilliantFirstHalfAway" => "上半场表现出色",
            "BrilliantSecondHalfHome" or "BrilliantSecondHalfAway" => "下半场表现出色",
            _ => "走势未确认"
        };
    }
}
