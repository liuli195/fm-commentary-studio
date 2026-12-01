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
            const string style = "把惊喜放在精彩动作，普通动作说得自然。";
            var key = StarterDrafts.ProfileKey(writer, style);
            var switched = new ModelChoice("another", "another", System.Text.Json.Nodes.JsonNode.Parse(
                """{"model":"another","endpoint":"http://localhost/write"}""").AsObject());
            if (StarterDrafts.ProfileKey(switched, style) != key)
                throw new InvalidDataException("Changing only the writer must retain the same base recordings and missing queue.");
            var drafts = new StarterDrafts(scratch.FullName, key);
            var next = drafts.Next();
            if (drafts.Words != 0 || drafts.LiveWords != 0 || next.All(task => task.Position != "kickoff"))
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
                    active.Any(task => !task.Live.HasValue) && !prompt.Contains("首次打底，预先整句录制", StringComparison.Ordinal))
                    throw new InvalidDataException("Initial writing must send the selected style and speakable starter requirements.");
                var replies = new List<object>();
                for (var i = 0; i < active.Length; i++)
                {
                    var task = active[i];
                    var id = (i + 1).ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
                    var existing = (task.Existing ?? Array.Empty<string>()).ToHashSet(StringComparer.Ordinal);
                    var text = task.Live is { } live
                        ? LiveCommentaryLines.Starters(live).Where(line => !existing.Contains(line.Text))
                            .Take(task.Count).Select(line => line.Text).ToArray()
                        : new[] { "脚下有球，比赛继续！" };
                    foreach (var line in text)
                        replies.Add(new { taskId = id, text = line, direction = "像在现场自然解说。", parameters = new { } });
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
            if (drafts.Words != 2 || drafts.LiveWords != 0)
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
            if (drafts.Words != 89 || drafts.LiveWords != 30 || drafts.Next().Length != 0 ||
                drafts.Ordinary.Sum(line => line.Text.Length) > 2000)
                throw new InvalidDataException("The generated library must satisfy the 89/30 quota and character limit.");
            var finalAudio = await audioCache.PrepareAsync("voice-a", drafts.Ordinary, Synthesize);
            if (finalAudio.Ready != 89 || audioCalls != 89)
                throw new InvalidDataException("Only ordinary starter lines should submit speech requests, once per missing recording.");
            var draft = LiveCommentaryLines.Choose(new LiveLineFacts(LiveScene.Skill, Player: "明远"), null, drafts.Live.Lines(LiveScene.Skill));
            var unnamed = LiveCommentaryLines.Choose(new LiveLineFacts(LiveScene.Skill), null, drafts.Live.Lines(LiveScene.Skill));
            if (draft is not { Named: true } || !draft.Text.StartsWith("明远", StringComparison.Ordinal) ||
                unnamed is not { Named: false } || unnamed.Text.Contains('{'))
                throw new InvalidDataException("The generated live library must be speakable with and without an identified player.");
            if (new StarterDrafts(scratch.FullName, StarterDrafts.ProfileKey(writer, "另一种写法")).Words != 0 ||
                new StarterDrafts(scratch.FullName, key).LiveWords != 30)
                throw new InvalidDataException("A different writing style must not reuse the previous drafts, and the original draft must persist.");

            const string legacyVoice = "legacy-voice";
            var legacyRoot = Path.Combine(scratch.FullName, "voice", BaseVoiceCache.VoiceKey(legacyVoice));
            Directory.CreateDirectory(legacyRoot);
            foreach (var position in StarterDrafts.Positions)
                File.WriteAllBytes(Path.Combine(legacyRoot, position.LegacyFile), clip);
            audioCache.RememberLastVoice(legacyVoice);
            if (audioCache.ReadLastVoice(Array.Empty<BaseVoiceLine>(), includeLegacy: true) is not
                { StarterComplete: true, Catalog.Count: 89 })
                throw new InvalidDataException("The old 89 recordings must remain readable from their indexed names without their source text.");
            var generatedVoiceKey = BaseVoiceCache.VoiceKey("voice-a");
            var pairedProfile = new ReadyStarterProfile(key, generatedVoiceKey);
            var pointer = Path.Combine(scratch.FullName, "last-ready.json");
            StarterDrafts.Write(pointer, pairedProfile);
            var restoredProfile = JsonSerializer.Deserialize<ReadyStarterProfile>(File.ReadAllBytes(pointer));
            if (audioCache.ReadLastVoice(new StarterDrafts(scratch.FullName, restoredProfile.DraftKey).Ordinary,
                    includeLegacy: true, readyVoiceKey: restoredProfile.VoiceKey) is not
                { StarterComplete: true, Catalog.Count: 89 } backed || backed.Key != generatedVoiceKey)
                throw new InvalidDataException("A completed generated library must reopen using its paired voice even when last match used another voice.");
            if (StarterDrafts.VoiceSignature("voice-a", key) ==
                StarterDrafts.VoiceSignature("voice-a", StarterDrafts.ProfileKey(writer, "另一种写法")))
                throw new InvalidDataException("A genuine writing profile switch must isolate its ordinary recording pool.");
            Console.WriteLine("Generated startup: blank install, partial reply, resume, 89 ordinary audio + 30 live text, style isolation, legacy 89.");
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }
}
