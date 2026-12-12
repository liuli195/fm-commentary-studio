using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class GeneratedStarterCheck
{
    internal static async Task Run(ModelChoice writer)
    {
        var scratch = Directory.CreateTempSubdirectory("fm-ai-first-run-");
        try
        {
            var unavailableStorage = Path.Combine(scratch.FullName, "record-path-blocked");
            File.WriteAllText(unavailableStorage, "occupied");
            var ready = new ReadyStarterProfile("draft", "voice");
            if (StarterDrafts.TryRememberReady(unavailableStorage, ready))
                throw new InvalidDataException("An unavailable ready record must report failure without blocking prepared recordings.");
            File.Delete(unavailableStorage);
            if (!StarterDrafts.TryRememberReady(unavailableStorage, ready) ||
                JsonSerializer.Deserialize<ReadyStarterProfile>(File.ReadAllBytes(Path.Combine(unavailableStorage, "last-ready.json"))) != ready)
                throw new InvalidDataException("A transient write failure must allow the prepared profile to be saved on retry.");

            const string style = "把惊喜放在精彩动作，普通动作说得自然。";
            var key = StarterDrafts.ProfileKey(writer, style);
            var switched = new ModelChoice("another", "another", System.Text.Json.Nodes.JsonNode.Parse(
                """{"model":"another","endpoint":"http://localhost/write"}""").AsObject());
            if (StarterDrafts.ProfileKey(switched, style) != key)
                throw new InvalidDataException("Changing only the writer must retain the same base recordings and missing queue.");
            var drafts = new StarterDrafts(scratch.FullName, key);
            var next = drafts.Next();
            if (drafts.Words != 0 || next.All(task => task.Position != "kickoff"))
                throw new InvalidDataException("A clean install must have an empty library and schedule the opening in its first batch.");

            AdaptiveWritingTask[] active = null;
            var partial = true;
            var requestCount = 0;
            using var http = new HttpClient(new TestHttpHandler(async request =>
            {
                requestCount++;
                using var sent = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
                var prompt = sent.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
                if (!prompt.Contains(style, StringComparison.Ordinal) ||
                    !prompt.Contains("首次打底，预先整句录制", StringComparison.Ordinal))
                    throw new InvalidDataException("Initial writing must send the selected style and speakable starter requirements.");
                var replies = new List<object>();
                for (var i = 0; i < active.Length; i++)
                {
                    var task = active[i];
                    var id = (i + 1).ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
                    var text = task.Scene switch
                    {
                        CommentaryScene.ShotSaved or CommentaryScene.PenaltySave or CommentaryScene.TippedSave => "{球员}扑到了这脚射门！",
                        CommentaryScene.Goal or CommentaryScene.ShotGoalSequence or CommentaryScene.CounterAttackGoal or
                            CommentaryScene.PenaltyGoal or CommentaryScene.ShootoutScored => "{球员}起脚打门！球进了！",
                        CommentaryScene.ShotBlockedSequence or CommentaryScene.ShotMissSequence or CommentaryScene.ShootoutMissed or
                            CommentaryScene.Woodwork => "{球员}没能把球打进！",
                        CommentaryScene.Run or CommentaryScene.RunAtPace or CommentaryScene.Dribble or CommentaryScene.OneOnOneChance => "{球员}带球突进！",
                        CommentaryScene.Interception or CommentaryScene.PassInterceptedSequence or CommentaryScene.Tackle => "{球员}断下了球！",
                        CommentaryScene.RedCard => "{球员}被红牌罚下！",
                        _ => "脚下有球，比赛继续！",
                    };
                    replies.Add(new { taskId = id, text, direction = "像在现场自然解说。", parameters = new { } });
                }
                var result = partial ? replies.AsEnumerable().Reverse().Take(2).ToArray() : replies.AsEnumerable().Reverse().ToArray();
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        choices = new[] { new { message = new { content = JsonSerializer.Serialize(result) } } },
                    })),
                };
            }));
            var client = new TextModelClient(http);
            active = next;
            drafts.Publish(active, await AdaptiveLineWriter.WriteAsync(client, writer, active, default, style: style));
            if (drafts.Words != 2)
                throw new InvalidDataException("A partial shuffled initial reply must keep the two valid starter drafts.");
            var written = drafts.Ordinary.Select(line => line.Position).ToHashSet();
            drafts = new StarterDrafts(scratch.FullName, key);
            partial = false;
            next = drafts.Next();
            if (drafts.Words != 2 || next.Any(task => written.Contains(task.Position)))
                throw new InvalidDataException("Restart must not request starter text that has already been accepted.");
            var audioCache = new BaseVoiceCache(Path.Combine(scratch.FullName, "voice"), TimeSpan.Zero);
            var audioCalls = 0;
            using var tone = new MemoryStream(new byte[] { 80, 1, 100, 1, 130, 1 });
            var clip = WavePcm.WrapMono16(tone, 24000);
            Task<byte[]> Synthesize(BaseVoiceLine line, CancellationToken token)
            {
                audioCalls++;
                return Task.FromResult(clip);
            }
            var firstAudio = await audioCache.PrepareAsync("voice-a", drafts.Ordinary, Synthesize);
            if (firstAudio.Ready != 2 || audioCalls != 2)
                throw new InvalidDataException("The first accepted starter recordings must be usable before the library is complete.");

            while ((active = drafts.Next()).Length > 0 && requestCount < 20)
                drafts.Publish(active, await AdaptiveLineWriter.WriteAsync(client, writer, active, default, style: style));
            if (drafts.Ordinary.Any(line => MatchIntroduction.IsLineupScene(line.Scene)) || drafts.Words != 88 || drafts.Ordinary.Any(line => line.Position == "shot") || drafts.Next().Length != 0 ||
                drafts.Ordinary.Sum(line => line.Text.Length) > 2000)
                throw new InvalidDataException("Starter quota or character limit failed. Missing: " +
                    string.Join(", ", drafts.Next().Select(task => task.Position)));
            var finalAudio = await audioCache.PrepareAsync("voice-a", drafts.Ordinary, Synthesize);
            if (finalAudio.Ready != 88 || audioCalls != 88)
                throw new InvalidDataException("Only ordinary starter lines should submit speech requests, once per missing recording.");
            drafts = new StarterDrafts(scratch.FullName, key);
            var catalogue = audioCache.ReadAvailable("voice-a", drafts.Ordinary);
            var replay = JsonSerializer.SerializeToNode(catalogue.ReplayInventory());
            var goal = replay["Clips"].AsArray().Single(row => (string)row["Position"] == "goal");
            if ((string)goal["OriginalText"] != "{球员}起脚打门！球进了！" || (string)goal["Text"] != "起脚打门！球进了！")
                throw new InvalidDataException("Starter replay lost the original script or playable body after restart.");
            var held = new CommentaryCue(CommentaryScene.HeldSave, "EventGoalkeeperHeld", 100, 1);
            var generic = catalogue.Select(held);
            var unsafeLegacy = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
            unsafeLegacy.Add(CommentaryScene.HeldSave, new Recording("unsafe.wav", generic.Audio, text: "看{球员}扑出了射门！"));
            unsafeLegacy.Add(CommentaryScene.ShotSaved, new Recording("plain.wav", generic.Audio, text: "救下来了！"),
                RecordingCatalog.GeneralSavePosition);
            if (unsafeLegacy.Reserve(held) is not { Clip.Name: "plain.wav", Subject: null } ||
                catalogue.Reserve(held)?.Subject != CalloutRole.Keeper ||
                RecordingCatalog.FromReplay(catalogue.ReplayInventory(), new Random(0)).Reserve(held)?.Subject != CalloutRole.Keeper)
                throw new InvalidDataException("An old recording with an unresolved slot must yield to a safe general clip.");
            if (generic == null ||
                generic.SpeechKey != SpokenLine.TextKey("扑到了这脚射门！") ||
                catalogue.Select(CommentaryScene.KeeperSpill) != null || catalogue.Select(CommentaryScene.GoalLineClearance) != null ||
                catalogue.Select(CommentaryScene.Goal)?.Name == generic.Name)
                throw new InvalidDataException("A confirmed save must select the fixed generic clip, only for compatible events.");
            var match = new MatchCommentary();
            var shot = new MatchSnapshot(400, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(1, 400, "EventDefaultShot", team: "Home") });
            if (match.Observe(shot, 2, false, catalogue.HasRecording).Next != null)
                throw new InvalidDataException("The opening kick must not speak in a clean installation.");
            var saved = new MatchSnapshot(403, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(2, 403, "EventGoalkeeperHeld", team: "Away") });
            var picked = match.Observe(saved, 2.8, false, catalogue.HasRecording).Next;
            if (picked?.Scene != CommentaryScene.HeldSave || picked.LiveLine != null ||
                catalogue.Reserve(picked)?.Clip.Name != generic.Name)
                throw new InvalidDataException("A save in the match feed must route to a fixed, accurate result.");
            catalogue.Add(CommentaryScene.HeldSave, new Recording("held.wav", generic.Audio, text: "门将把球抱住。"));
            if (catalogue.Select(held)?.Name != "held.wav")
                throw new InvalidDataException("A dedicated save must remain the first choice.");

            catalogue.Add(CommentaryScene.ShotSaved, new Recording("old-claimed.wav", generic.Audio, adaptive: true, text: "门将稳稳抱住。"));
            var parry = new CommentaryCue(CommentaryScene.ParriedSave, "EventParry", 100, 1);
            if (catalogue.Select(parry)?.Name != generic.Name)
                throw new InvalidDataException("Legacy event-specific speech cannot stand in for a neutral save.");
            catalogue.MatchSentenceLimit = 1;
            catalogue.MatchSentenceCount = line => line.Full == SpokenLine.TextKey("门将把球抱住。") ? 1 : 0;
            if (catalogue.Select(held)?.Name != generic.Name)
                throw new InvalidDataException("An unavailable dedicated line must leave its compatible shared backup playable.");
            // Recreate a previously complete installation using its existing words and audio.
            var oldKick = drafts.Ordinary.First(line => line.Position == "goal") with { Scene = CommentaryScene.Shot, Position = "shot" };
            var oldWords = drafts.Ordinary.Where(line => line.Position != RecordingCatalog.GeneralSavePosition)
                .Append(oldKick).Select(line => line with { OriginalText = null }).ToArray();
            var upgradeKey = StarterDrafts.ProfileKey(writer, "升级样例");
            var upgradeDraftPath = Path.Combine(scratch.FullName, upgradeKey, "ordinary.json");
            StarterDrafts.Write(upgradeDraftPath, oldWords);
            var upgrade = new StarterDrafts(scratch.FullName, upgradeKey);
            var upgradeSignature = StarterDrafts.VoiceSignature("upgrade", upgradeKey);
            audioCalls = 0;
            await audioCache.PrepareAsync(upgradeSignature, oldWords, Synthesize);
            var audioFolder = Path.Combine(scratch.FullName, "voice", BaseVoiceCache.VoiceKey(upgradeSignature));
            var originalHashes = Directory.GetFiles(audioFolder, "*.wav").ToDictionary(path => path,
                path => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))));
            active = upgrade.Next();
            if (originalHashes.Count != 88 || active.Length != 1 || active[0].Position != RecordingCatalog.GeneralSavePosition)
                throw new InvalidDataException("The upgrade must only ask for the new general save.");
            upgrade.Publish(active, await AdaptiveLineWriter.WriteAsync(client, writer, active, default, style: style));
            audioCalls = 0;
            var upgraded = await audioCache.PrepareAsync(upgradeSignature, upgrade.Ordinary, Synthesize);
            if (upgraded.Ready != 88 || audioCalls != 1 || originalHashes.Any(pair =>
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(pair.Key))) != pair.Value))
                throw new InvalidDataException("Upgrade must generate one recording and preserve all 88 existing wave files.");
            audioCalls = 0;
            var reloadedUpgrade = new StarterDrafts(scratch.FullName, upgradeKey);
            var reused = await audioCache.PrepareAsync(upgradeSignature, reloadedUpgrade.Ordinary, Synthesize);
            if (Directory.GetFiles(audioFolder, "*.wav").Length != 89 || reused.Ready != 88 || audioCalls != 0 ||
                reloadedUpgrade.Next().Length != 0)
                throw new InvalidDataException("A complete upgraded library must reopen all active starters without any new requests.");
            var oldDraftPath = Path.Combine(scratch.FullName, key, "live.json");
            if (File.Exists(oldDraftPath))
                throw new InvalidDataException("Fresh installations only persist fixed starter drafts.");
            File.WriteAllText(oldDraftPath, "existing event drafts");
            if (new StarterDrafts(scratch.FullName, StarterDrafts.ProfileKey(writer, "另一种写法")).Words != 0 ||
                new StarterDrafts(scratch.FullName, key).Next().Length != 0 || File.ReadAllText(oldDraftPath) != "existing event drafts")
                throw new InvalidDataException("A different writing style must not reuse the previous drafts, and the original draft must persist.");

            const string legacyVoice = "legacy-voice";
            var legacyRoot = Path.Combine(scratch.FullName, "voice", BaseVoiceCache.VoiceKey(legacyVoice));
            Directory.CreateDirectory(legacyRoot);
            foreach (var position in StarterDrafts.Positions.Where(position => position.LegacyFile != null))
                File.WriteAllBytes(Path.Combine(legacyRoot, position.LegacyFile), clip);
            audioCache.RememberLastVoice(legacyVoice);
            if (audioCache.ReadLastVoice(Array.Empty<BaseVoiceLine>(), includeLegacy: true) is not
                { StarterComplete: false, Catalog.Count: 87 })
                throw new InvalidDataException("The old 88 recordings must remain readable from their indexed names without their source text.");
            var legacyDraftKey = StarterDrafts.ProfileKey(writer, "");
            var selectedSignature = StarterDrafts.VoiceSignature(legacyVoice, legacyDraftKey);
            var legacyVoiceKey = StarterDrafts.LegacyVoiceKey(legacyVoice, "");
            var migratedDrafts = new StarterDrafts(scratch.FullName, legacyDraftKey);
            using (var startup = new BaseVoiceRun(audioCache, selectedSignature, migratedDrafts.Ordinary,
                includeAdaptive: true, legacyVoiceKey: legacyVoiceKey))
            {
                await startup.Completion;
                var available = new HashSet<string>();
                var inventory = new RecordingCatalog(new Random(1), shareStarterRecordings: true);
                startup.DrainInto(inventory, (line, recording) => available.Add(line.Position));
                var missing = migratedDrafts.Next(recorded: available);
                if (available.Count != 87 || missing.Length != 1 || missing[0].Position != RecordingCatalog.GeneralSavePosition)
                    throw new InvalidDataException("Selecting an audio-only legacy installation with its current draft key must request just the missing generic save.");
                active = missing;
                migratedDrafts.Publish(missing, await AdaptiveLineWriter.WriteAsync(client, writer, missing, default, style: style));
                audioCalls = 0;
                await audioCache.PrepareAsync(selectedSignature, migratedDrafts.Ordinary, Synthesize);
                if (audioCalls != 1)
                    throw new InvalidDataException("An audio-only library upgrade must synthesize only the missing recording.");
            }

            var restartedCache = new BaseVoiceCache(Path.Combine(scratch.FullName, "voice"));
            var restartedDrafts = new StarterDrafts(scratch.FullName, legacyDraftKey);
            var migratedProfile = new ReadyStarterProfile(legacyDraftKey, BaseVoiceCache.VoiceKey(selectedSignature), "", legacyVoiceKey);
            if (!StarterDrafts.TryRememberReady(scratch.FullName, migratedProfile))
                throw new InvalidDataException("The merged library must persist its ready selection.");
            var restartPointer = JsonSerializer.Deserialize<ReadyStarterProfile>(
                File.ReadAllBytes(Path.Combine(scratch.FullName, "last-ready.json")));
            if (restartedCache.ReadLastVoice(restartedDrafts.Ordinary, includeLegacy: true,
                    readyVoiceKey: restartPointer.VoiceKey, legacyVoiceKey: restartPointer.LegacyVoiceKey) is not
                { StarterComplete: true, Catalog.Count: 88 } merged || merged.Key != migratedProfile.VoiceKey)
                throw new InvalidDataException("The last ready selection must reopen the entire merged library after restart.");
            using (var restarted = new BaseVoiceRun(restartedCache, selectedSignature, restartedDrafts.Ordinary,
                includeAdaptive: true, legacyVoiceKey: legacyVoiceKey))
            {
                await restarted.Completion;
                var available = new HashSet<string>();
                restarted.DrainInto(new RecordingCatalog(new Random(1)), (line, recording) => available.Add(line.Position));
                if (available.Count != 88 || restartedDrafts.Next(recorded: available).Length != 0)
                    throw new InvalidDataException("Reopening the selected library must load all its positions with no new writing.");
            }

            foreach (var (voice, selectedStyle) in new[] { ("different-voice", ""), (legacyVoice, "另一种写法") })
            {
                var isolatedDraftKey = StarterDrafts.ProfileKey(writer, selectedStyle);
                using var isolated = new BaseVoiceRun(restartedCache, StarterDrafts.VoiceSignature(voice, isolatedDraftKey),
                    Array.Empty<BaseVoiceLine>(), includeAdaptive: true,
                    legacyVoiceKey: StarterDrafts.LegacyVoiceKey(voice, selectedStyle));
                await isolated.Completion;
                var isolatedCatalog = new RecordingCatalog(new Random(1));
                isolated.DrainInto(isolatedCatalog);
                if (isolatedCatalog.Count != 0)
                    throw new InvalidDataException("Changing voice or using a custom style must not import the legacy pool.");
            }
            var generatedVoiceKey = BaseVoiceCache.VoiceKey("voice-a");
            var pairedProfile = new ReadyStarterProfile(key, generatedVoiceKey);
            var pointer = Path.Combine(scratch.FullName, "last-ready.json");
            StarterDrafts.Write(pointer, pairedProfile);
            var restoredProfile = JsonSerializer.Deserialize<ReadyStarterProfile>(File.ReadAllBytes(pointer));
            if (audioCache.ReadLastVoice(new StarterDrafts(scratch.FullName, restoredProfile.DraftKey).Ordinary,
                    includeLegacy: true, readyVoiceKey: restoredProfile.VoiceKey) is not
                { StarterComplete: true, Catalog.Count: 88 } backed || backed.Key != generatedVoiceKey)
                throw new InvalidDataException("A completed generated library must reopen using its paired voice even when last match used another voice.");
            if (StarterDrafts.VoiceSignature("voice-a", key) ==
                StarterDrafts.VoiceSignature("voice-a", StarterDrafts.ProfileKey(writer, "另一种写法")))
                throw new InvalidDataException("A genuine writing profile switch must isolate its ordinary recording pool.");
            Console.WriteLine("Generated startup: blank install, resume, old audio reuse with one request, restart, and voice/style isolation.");
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }
}
