using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class SettingsCheck
{
    internal static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("fm-settings-");
        var path = Path.Combine(temp.FullName, "config.json");
        try
        {
            var first = PluginConfiguration.Load(path);
            var stored = JsonNode.Parse(File.ReadAllText(path));
            Check(first.CommentaryStyle.Length > 100 && first.TacticalAnalysisMaxCharacters == 100 &&
                first.MatchStreamingBudgetCharacters == 1000 && stored["backgroundSearch"]["enabled"].GetValue<bool>(),
                "First launch must write complete settings, both limits, search and an editable style.");

            foreach (var style in new[] { "", "旧的自定义风格。" })
                CheckMigration(path, style);
            File.WriteAllText(path, """{"voiceProfiles":[{"id":"bad","voice":"two words","apiKey":"secret-example"}]}""");
            try { PluginConfiguration.Load(path); throw new Exception("An invalid voice was allowed to become active."); }
            catch (InvalidDataException error) { Check(!error.Message.Contains("secret-example"), "A secret leaked in an error."); }

            var text = new string('球', 49) + "。";
            var reply = JsonSerializer.Serialize(new { text, direction = "自然", parameters = new { } });
            Check(DoubaoSpeechClient.EstimateBillableCharacters(text) == 99 &&
                AdaptiveLineWriter.Parse(CommentaryScene.TacticalAnalysis, "tactics", reply, out _, 99).Text == text,
                "49 Han characters and one punctuation mark must fit a limit of 99.");
            try
            {
                AdaptiveLineWriter.Parse(CommentaryScene.TacticalAnalysis, "tactics", reply, out _, 98);
                throw new Exception("A 99-character tactical line passed a 98-character limit.");
            }
            catch (InvalidDataException) { }
            Console.WriteLine("Settings: first launch, old libraries, editing, read-only recovery and billable text passed.");
        }
        finally { temp.Delete(true); }
    }

    private static void CheckMigration(string path, string oldStyle)
    {
        var writerRow = new { id = "one", model = "m", endpoint = "https://example.invalid/write" };
        var voiceRow = new { id = "voice", provider = DoubaoSpeechClient.Provider, model = DoubaoSpeechClient.Model,
            endpoint = "https://example.invalid/unused", voice = "v1", apiKey = "secret-example" };
        File.WriteAllText(path, JsonSerializer.Serialize(new { commentaryStyle = oldStyle,
            textModels = new[] { writerRow, writerRow with { id = "two" } }, activeTextModel = "two",
            voiceProfiles = new[] { voiceRow }, activeVoiceProfile = "voice", captureLiveSpeech = false,
            routineCommentaryIntervalSeconds = 0, matchStreamingBudgetYuan = 0, backgroundSearch = new { enabled = false } }));
        var oldDraftKey = BaseVoiceCache.VoiceKey(JsonSerializer.Serialize(new[] {
            "zh", "starter-v1", "two", writerRow.endpoint, "m", oldStyle }));
        var folder = Path.Combine(Path.GetDirectoryName(path), "starter-drafts");
        var oldLine = new BaseVoiceLine(CommentaryScene.Goal, "进了！", "goal", "兴奋");
        StarterDrafts.Write(Path.Combine(folder, oldDraftKey, "ordinary.json"), new[] { oldLine });
        var originalVoice = JsonSerializer.Serialize(new[] { voiceRow.provider, voiceRow.endpoint, voiceRow.model, "v1" });
        var cache = new BaseVoiceCache(Path.Combine(Path.GetDirectoryName(path), "voice-cache"), TimeSpan.Zero);
        var oldSignature = StarterDrafts.VoiceSignature(originalVoice, oldDraftKey);
        using var sample = new MemoryStream(new byte[] { 80, 1, 100, 1, 130, 1 });
        var wave = WavePcm.WrapMono16(sample, 24000);
        var recorded = cache.PrepareAsync(oldSignature, new[] { oldLine }, (_, _) => Task.FromResult(wave)).GetAwaiter().GetResult();
        Check(recorded.Ready == 1, "The legacy fixture must contain a playable recording.");
        var config = PluginConfiguration.Load(path);
        Check(config.StarterLibraryKey == oldDraftKey && config.SelectedVoice.VoiceSignature == originalVoice &&
            config.SelectedTextModel.Id == "two" && config.BackgroundSearch == null && config.MatchStreamingBudgetCharacters == 0 &&
            config.RoutineCommentaryIntervalSeconds == 0, "Upgrade lost partial drafts, a voice, selection, zero or disabled setting.");
        var before = File.ReadAllText(path);
        var draft = PluginConfiguration.EditServices(config);
        draft["commentaryStyle"] = "新写词风格。";
        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        try
        {
            try { PluginConfiguration.SaveSettings(path, draft); throw new Exception("Saving to a read-only file succeeded."); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            Check(File.ReadAllText(path) == before && config.CommentaryStyle != "新写词风格。", "A failed save changed live settings.");
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
        PluginConfiguration.SaveSettings(path, draft);
        var reopened = PluginConfiguration.Load(path);
        var drafts = new StarterDrafts(folder, reopened.StarterLibraryKey);
        Check(reopened.CommentaryStyle == "新写词风格。" && drafts.Ordinary.Single().Text == oldLine.Text &&
            drafts.Next().All(task => task.Position != oldLine.Position) && reopened.SelectedVoice.VoiceSignature == originalVoice,
            "Editing the style must reuse old words and voice after restart.");
        var selectedVoice = StarterDrafts.VoiceSignature(reopened.SelectedVoice.VoiceSignature, reopened.StarterLibraryKey);
        var reused = cache.PrepareAsync(selectedVoice, drafts.Ordinary, (_, _) =>
            throw new Exception("Existing speech was requested again.")).GetAwaiter().GetResult();
        Check(reused.Generated == 0 && cache.ReadAvailable(selectedVoice, drafts.Ordinary).Select(CommentaryScene.Goal) != null,
            "An old recording must remain playable after changing style, without recording it again.");
        var modified = reopened.Edit();
        modified["matchStreamingBudgetYuan"] = 1;
        File.WriteAllText(path, modified.ToJsonString());
        try { PluginConfiguration.Load(path); throw new Exception("Conflicting budget fields were accepted."); }
        catch (InvalidDataException) { }
        Check(File.ReadAllText(path) == modified.ToJsonString(), "Invalid settings must remain available for correction.");
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidDataException(message);
    }
}
