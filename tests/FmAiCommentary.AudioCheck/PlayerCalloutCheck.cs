using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class PlayerCalloutCheck
{
    private const string Expected = "你是足球解说员，请保持激情和快速的解说风格。 用足球现场直播的方式喊出球员的名字，前面的几个字保持快速、清晰、连贯的语调，把情绪和力量集中在最后两个字上，最后两个字明显向上扬起，在最高处收住。";

    internal static async Task Run(ModelChoice voice, string response)
    {
        var folder = Directory.CreateTempSubdirectory("fm-player-callout-");
        try
        {
            var file = new PromptSettingsFile(folder.FullName, null);
            var sent = new ConcurrentQueue<JsonNode>();
            var usage = new ConcurrentQueue<SpeechRequestUsage>();
            using var http = new HttpClient(new TestHttpHandler(async request =>
            {
                sent.Enqueue(JsonNode.Parse(await request.Content.ReadAsStringAsync()));
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response) };
            }));
            var speech = new DoubaoSpeechClient(http, usage.Enqueue, prompts: file);
            var match = Guid.NewGuid();
            var names = new[] { "梅西", "哈兰德", "德布劳内", "索博斯洛伊", "莱万多夫斯基", "克瓦拉茨赫利亚",
                "门迪", "阿利松", "多纳鲁马", "特尔施特根", "乔丹·皮克福德", "吉安路易吉·布冯" };
            var roster = Enumerable.Range(0, 25).Select(i => new MatchPlayer(i + 1, i < 11 || i >= 22 ? "Home" : "Away",
                i < names.Length ? names[i] : i == 13 ? "梅西" : "球员" + i) { Starter = i < 22, KnownRealPlayer = true }).ToArray();
            var opening = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>()) { Stage = OpeningStage.Lineup };
            var career = Guid.NewGuid();
            PlayerCallouts Open() => new(new BaseVoiceCache(folder.FullName, TimeSpan.Zero, prompts: file),
                (model, line, token, owner) => speech.SynthesizeAsync(model, line, token, SpeechPurpose.PlayerName, owner), null);
            var calls = Open();
            calls.Observe(opening, roster[1..], voice, match, career);
            await calls.Completion;
            if (!sent.IsEmpty) throw new InvalidDataException("Unconfirmed lineup triggered paid names.");
            var switched = roster.ToArray();
            switched[0] = switched[0] with { Starter = false };
            switched[22] = switched[22] with { Starter = true };
            calls.Observe(opening, roster, null, match, career);
            calls.Observe(opening, switched[2..], voice, match, career);
            await calls.Completion;
            if (!sent.IsEmpty) throw new InvalidDataException("A withdrawn lineup must not start requests when the voice arrives.");
            calls.Observe(opening, roster, voice, match, career);
            calls.Observe(opening, roster, voice, match, career);
            await calls.Completion;
            if (sent.Count != 22 || roster.Take(22).Any(p => calls.Ready(p) == null) ||
                calls.Ready(roster[0]).Name == calls.Ready(roster[13]).Name ||
                usage.Count(u => u.Result == null && u.MatchId == match && u.Purpose == SpeechPurpose.PlayerName) != 22)
                throw new InvalidDataException("Need one name per starter under the current match.");
            calls.Observe(new MatchSnapshot(600, 0, 0, MatchMode.Highlights, new[]
            {
                new MatchSignal(4, 601, "EventSubstitution", team: "Home", incomingPlayers: roster[22..])
            }), switched, voice, match, career);
            await calls.Completion;
            if (sent.Count != 22) throw new InvalidDataException("Future substitutions are not confirmed yet.");
            foreach (var name in names)
            {
                var body = sent.First(request => (string)request["text"] == name + "！");
                var options = body["voice_settings"];
                if ((string)body["text"] != name + "！" || (string)options["instructions"].AsArray().Single() != Expected ||
                    (double)options["speed"] != 1.1 || (double)options["volume"] != 1 || options.AsObject().ContainsKey("pitch"))
                    throw new InvalidDataException("Name speech must send only the approved instruction once.");
            }
            var substitution = new MatchSnapshot(600, 0, 0, MatchMode.Highlights, new[]
            {
                new MatchSignal(5, 600, "EventSubstitution", team: "Home", incomingPlayers: roster[22..24])
            });
            calls.Observe(substitution, roster, voice, match, career);
            calls.Observe(substitution, roster, voice, match, career);
            await calls.Completion;
            if (sent.Count != 24 || roster.Take(24).Any(p => calls.Ready(p) == null) || calls.Ready(roster[24]) != null)
                throw new InvalidDataException("Only confirmed incoming players may add names.");

            var first = calls.Ready(roster[0]);
            var gate = new CalloutPolicy();
            var greatSave = new MatchCommentary().Observe(new MatchSnapshot(600, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(10, 600, "EventGreatSaveHeldWindy", team: "Home", playerId: 1) }), 1, false, _ => true).Next;
            var selected = new RecordingSelection(new Recording("save", null, text: "接住了！", originalText: "{球员}接住了！"),
                RecordingCatalog.GeneralSavePosition) { Scene = CommentaryScene.ShotSaved };
            CalloutDecision BeforePlay(Guid fixture, ModelChoice locked) =>
                gate.Choose(fixture, greatSave, selected, roster, p => calls.Ready(p, fixture, locked), file.Read().球员点名, 12);
            if (BeforePlay(match, voice).Name != first || BeforePlay(Guid.NewGuid(), voice).Name != null ||
                BeforePlay(match, null).Name != null)
                throw new InvalidDataException("A key event must still match the current fixture and locked voice.");
            var live = new MatchSnapshot(610, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
            calls.Pause();
            calls.Observe(live, roster, voice, match, career);
            await calls.Completion;
            if (sent.Count != 24 || roster.Take(24).Any(p => calls.Ready(p) == null) || calls.Ready(roster[24]) != null)
                throw new InvalidDataException("Re-enabling in live play lost confirmed starters or substitutes.");
            var path = Directory.GetFiles(folder.FullName, first.Name, SearchOption.AllDirectories).Single();
            var restarted = Open();
            career = Guid.NewGuid();
            restarted.Observe(opening, roster, voice, Guid.NewGuid(), career);
            await restarted.Completion;
            if (sent.Count != 24 || restarted.Ready(roster[0])?.Name != first.Name)
                throw new InvalidDataException("Real players must reuse recordings across fixtures, saves and restarts.");
            File.WriteAllText(path, "broken");
            var originalRoster = roster.ToArray();
            roster[1] = roster[1] with { Name = "哈兰" };
            roster[2] = roster[2] with { KnownRealPlayer = false };
            restarted.Observe(opening, roster, voice, Guid.NewGuid(), career);
            await restarted.Completion;
            if (sent.Count != 27 || restarted.Ready(roster[0]) == null || restarted.Ready(roster[1])?.Text != "哈兰！")
                throw new InvalidDataException("Only corrupted, renamed and changed identities should need recording.");
            restarted.Observe(opening, roster, voice, Guid.NewGuid(), career);
            await restarted.Completion;
            if (sent.Count != 27) throw new InvalidDataException("Repaired names should play on the next fixture.");
            restarted.Observe(opening, roster, voice, Guid.NewGuid(), Guid.NewGuid());
            await restarted.Completion;
            if (sent.Count != 28 || (string)sent.Last()["text"] != "德布劳内！")
                throw new InvalidDataException("Generated player IDs must not cross saves.");

            var settingsPath = Path.Combine(folder.FullName, "prompts.json");
            File.WriteAllText(settingsPath, """{"球员点名":{"提示词":"新的点名指令","语速":1.2,"音量":0.9}}""");
            calls.Observe(new MatchSnapshot(601, 0, 0, MatchMode.Highlights, new[]
            {
                new MatchSignal(6, 601, "EventReplacingInjuredPlayer", team: "Home", incomingPlayers: roster[24..])
            }), originalRoster, voice, match, career);
            await calls.Completion;
            var optionsNow = sent.Last()["voice_settings"];
            if ((string)optionsNow["instructions"].AsArray().Single() != "新的点名指令" ||
                (double)optionsNow["speed"] != 1.2 || (double)optionsNow["volume"] != 0.9 ||
                calls.Ready(roster[0]) != first || JsonSerializer.Deserialize<RecordedPrompt>(File.ReadAllText(path + ".prompt.json")).Instruction != Expected)
                throw new InvalidDataException("New substitutes need current settings without relabelling prepared clips.");

            var one = roster.Select((p, i) => i == 0 ? p : p with { Name = null }).ToArray();
            async Task CheckRequestCount(ModelChoice model, int expected)
            {
                restarted.Observe(opening, one, model, Guid.NewGuid(), career);
                await restarted.Completion;
                if (sent.Count != expected || restarted.Ready(one[0]) == null)
                    throw new InvalidDataException($"Name reuse expected {expected} requests but saw {sent.Count}.");
            }
            sent.Clear();
            await CheckRequestCount(voice, 1);
            File.WriteAllText(settingsPath, """{"球员点名":{"提示词":"新的点名指令","语速":1.2,"音量":0.9,"间隔秒数":12}}""");
            await CheckRequestCount(voice, 1);
            File.WriteAllText(settingsPath, """{"球员点名":{"提示词":"改指令","语速":1.2,"音量":0.9}}""");
            await CheckRequestCount(voice, 2);
            File.WriteAllText(settingsPath, """{"球员点名":{"提示词":"改指令","语速":1.1,"音量":0.9}}""");
            await CheckRequestCount(voice, 3);
            File.WriteAllText(settingsPath, """{"球员点名":{"提示词":"改指令","语速":1.1,"音量":1.0}}""");
            await CheckRequestCount(voice, 4);
            var otherVoice = new ModelChoice("other", "另一音色", new JsonObject
            {
                ["model"] = voice.Model, ["provider"] = voice.Provider, ["voice"] = "S_Other", ["apiKey"] = voice.ApiKey
            });
            await CheckRequestCount(otherVoice, 5);
            if (BeforePlay(match, otherVoice).Name != null)
                throw new InvalidDataException("Do not play a prepared name under a different voice.");

            File.WriteAllText(settingsPath, "{}");
            var waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            var reused = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var slow = new PlayerCallouts(new BaseVoiceCache(folder.FullName, prompts: file), (_, _, _, _) =>
            {
                waiting.TrySetResult(true);
                return release.Task;
            }, _ => reused.TrySetResult(true));
            var missing = one.ToArray();
            missing[0] = missing[0] with { Name = "另一读法" };
            slow.Observe(opening, missing, voice, match, career);
            await waiting.Task.WaitAsync(TimeSpan.FromSeconds(2));
            var pending = slow.Completion;
            using var pcm = new MemoryStream(new byte[] { 40, 1, 100, 1 });
            var validAudio = WavePcm.WrapMono16(pcm, 24000);
            try
            {
                missing[22] = originalRoster[22];
                slow.Observe(substitution, missing, voice, match, career);
                pending = slow.Completion;
                if (await Task.WhenAny(reused.Task, Task.Delay(2000)) != reused.Task || slow.Ready(missing[0]) != null)
                    throw new InvalidDataException("A slow request must not block a cached substitute.");
                slow.Observe(opening, one, voice, Guid.NewGuid(), career);
            }
            finally
            {
                release.SetResult(validAudio);
                await pending;
                await slow.Completion;
            }
            if (slow.Ready(missing[0]) != null || slow.Ready(one[0])?.Name != first.Name)
                throw new InvalidDataException("A late result was attached to a different fixture.");

            var limited = new BaseVoiceCache(folder.FullName, TimeSpan.Zero, prompts: file);
            limited.SetGeneralCapacity(1);
            var attempts = 0;
            var failure = new PlayerCallouts(limited, (_, _, _, _) =>
            {
                if (++attempts <= 3) throw new VoiceServiceException(VoiceServiceFailure.TryAgain);
                return Task.FromResult(attempts == 4 ? Array.Empty<byte>() : validAudio);
            }, null);
            async Task CheckFailure(int count, bool ready)
            {
                failure.Observe(opening, missing, voice, Guid.NewGuid(), career);
                await failure.Completion;
                if (attempts != count || (failure.Ready(missing[0]) != null) != ready)
                    throw new InvalidDataException($"Unexpected request count or readiness after {count} name attempts.");
            }
            await CheckFailure(0, false);
            limited.SetGeneralCapacity(10000000);
            await CheckFailure(3, false);
            await CheckFailure(4, false);
            await CheckFailure(5, true);

            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var unblock = new TaskCompletionSource<byte[]>();
            var paid = 0;
            var paused = new PlayerCallouts(limited, (_, _, token, _) =>
            {
                if (System.Threading.Interlocked.Increment(ref paid) != 1) return Task.FromResult(validAudio);
                token.Register(() =>
                {
                    unblock.TrySetCanceled(token);
                    // Simulate the transport still closing after releasing its response.
                    System.Threading.SpinWait.SpinUntil(() => System.Threading.Volatile.Read(ref paid) > 1, 200);
                });
                entered.TrySetResult(true);
                return unblock.Task;
            }, null);
            var queued = one.ToArray();
            queued[1] = queued[1] with { Name = "新名字甲" };
            paused.Observe(opening, queued, voice, match, career);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            queued[22] = queued[22] with { Name = "新名字乙" };
            paused.Observe(substitution, queued, voice, match, career);
            var previous = paused.Completion;
            paused.Pause();
            try { await previous.WaitAsync(TimeSpan.FromSeconds(2)); }
            finally { unblock.TrySetResult(validAudio); }
            if (paid != 1) throw new InvalidDataException("Queued names dispatched while disabled.");
            paused.Observe(live, queued, voice, match, career);
            await paused.Completion;
            if (paid != 3 || paused.Ready(queued[1]) == null || paused.Ready(queued[22]) == null)
                throw new InvalidDataException("Paused starter requests were not resumed.");
            paused.Pause();
            paused.Observe(live, queued, voice, Guid.NewGuid(), career);
            await paused.Completion;
            if (paused.Ready(queued[1]) != null) throw new InvalidDataException("A different fixture retained the paused lineup.");
            paused.Observe(opening, queued, voice, match, career);
            await paused.Completion;
            paused.Reset();
            paused.Observe(live, queued, voice, match, Guid.NewGuid());
            await paused.Completion;
            if (paused.Ready(queued[1]) != null) throw new InvalidDataException("A load retained the paused lineup.");

            var side = roster.Append(new MatchPlayer(26, "Away", "替补甲")).ToArray();
            var prepared = new PlayerCallouts(new BaseVoiceCache(Path.Combine(folder.FullName, "event-ids")),
                (_, _, _, _) => { System.Threading.Interlocked.Increment(ref paid); return Task.FromResult(validAudio); }, null);
            paid = 0;
            void Substitute(int index, string code, string team, params int[] ids)
            {
                var signal = new MatchSignal(index, 11000, code, team: team) { SubstitutionIds = ids };
                prepared.Observe(new MatchSnapshot(11000, 0, 0, MatchMode.Idle, new[] { signal }), side, voice, match, career);
            }
            Substitute(898, "EventSubstitution", "Home", 1, 23);
            await prepared.Completion;
            if (paid != 0) throw new InvalidDataException("An event without a confirmed lineup cannot identify a new player.");
            prepared.Observe(opening, side, voice, match, career);
            await prepared.Completion;
            Substitute(899, "EventSubstitutionAtHalfTime", "Away", 26, 12, 0, 0);
            Substitute(899, "EventSubstitutionAtHalfTime", "Away", 26, 12, 0, 0);
            Substitute(1143, "EventSubstitution", "Home", 1, 23);
            Substitute(1143, "EventSubstitution", "Home", 1, 23);
            await prepared.Completion;
            if (paid != 24 || prepared.Ready(side[25]) == null || prepared.Ready(side[22]) == null ||
                prepared.Ready(side[0]) == null || prepared.Ready(side[11]) == null)
                throw new InvalidDataException("Confirmed halftime and regular substitutions must queue each new ID once regardless of event slot order.");
            Substitute(1144, "EventSubstitution", "Home", 24);
            Substitute(1145, "EventSubstitution", "Home", 24, 25);
            Substitute(1146, "EventSubstitution", "Home", 24, 1);
            Substitute(1147, "EventSubstitution", "Home", 24, 13);
            Substitute(1148, "EventSubstitution", "Home", 24, 2, 9999);
            Substitute(1149, "EventDoubleSubstitution", "Home", 2, 24);
            await prepared.Completion;
            if (paid != 24 || prepared.Ready(side[23]) != null || prepared.Ready(side[24]) != null)
                throw new InvalidDataException("Incomplete, wrong-team, off-field and ambiguous participants cannot authorize names.");
            Substitute(1150, "EventDoubleSubstitution", "Home", 24, 23, 2, 25);
            Substitute(1150, "EventDoubleSubstitution", "Home", 25, 2, 23, 24);
            await prepared.Completion;
            if (paid != 26 || prepared.Ready(side[23]) == null || prepared.Ready(side[24]) == null)
                throw new InvalidDataException("A confirmed substitute can come off in a later double substitution.");
            side[2] = side[2] with { Name = null };
            side = side.Append(new MatchPlayer(27, "Home", "替补乙")).Append(new MatchPlayer(28, "Home", null)).ToArray();
            Substitute(1151, "EventDoubleSubstitution", "Home", 3, 27, 4, 28);
            await prepared.Completion;
            if (paid != 27 || prepared.Ready(side[26]) == null || prepared.Ready(side[27]) != null)
                throw new InvalidDataException("Missing names must not block another confirmed substitute's recording.");
        }
        finally { folder.Delete(true); }
    }
}
