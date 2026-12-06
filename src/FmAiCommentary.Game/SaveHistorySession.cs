using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FmAiCommentary;

internal sealed record SaveFileVersion(string Path, long Size, DateTime Written)
{
    internal string Key => BaseVoiceCache.VoiceKey(Path + "/" + Size + "/" + Written.Ticks);
    internal static SaveFileVersion Read(string path)
    {
        if (path == null)
            return null;
        try
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return new(path, file.Length, File.GetLastWriteTimeUtc(path));
        }
        catch (Exception) { return null; }
    }
}

internal sealed class SaveHistorySession
{
    internal event Action<bool> LoadResult;
    private bool awaitingLoadResult;
    private bool pending;
    private bool leftWorld;
    private bool hasLoadedCareer;
    private SaveFileVersion selected;
    private SaveFileVersion active;
    private SaveFileVersion saving;
    internal bool IsSaving => !pending && saving != null && saving == active;
    internal SaveFileVersion PreviousSavedVersion { get; private set; }
    internal SaveFileVersion CareerVersion { get; private set; }
    internal void Saving(string path)
    {
        var before = CurrentFile;
        saving = before != null && string.Equals(before.Path, path, StringComparison.OrdinalIgnoreCase) ? before : null;
    }

    internal void Saved()
    {
        var before = saving;
        saving = null;
        if (pending || before == null || active != before) return;
        var next = SaveFileVersion.Read(before.Path);
        if (next != null && next != before && next.Written >= before.Written)
        {
            PreviousSavedVersion = before;
            active = next;
        }
    }

    internal SaveFileVersion CurrentFile
    {
        get
        {
            if (IsSaving) return saving;
            var loaded = active;
            return !pending && loaded != null && SaveFileVersion.Read(loaded.Path) == loaded &&
                !pending && loaded == active ? loaded : null;
        }
    }
    internal bool Pending => pending;
    internal long Generation { get; private set; }

    internal static bool MatchesSelectedFileName(string value, string mappedPath) => IsRelativeSavePath(value) &&
        Path.GetFileName(value) == value && string.Equals(value, Path.GetFileName(mappedPath), StringComparison.OrdinalIgnoreCase);

    internal static string FileEntryPath(string path, string name)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            return null;
        if (string.Equals(Path.GetExtension(path), ".fm", StringComparison.OrdinalIgnoreCase))
            return path;
        return !string.IsNullOrWhiteSpace(name) && Path.GetFileName(name) == name &&
            string.Equals(Path.GetExtension(name), ".fm", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(path, name) : null;
    }

    internal static string SplitRecordPath(IReadOnlyList<string> values)
    {
        if (values.Count != 3 || values.Count(value => string.Equals(value, ".fm", StringComparison.OrdinalIgnoreCase)) != 1)
            return null;
        var extension = values.Single(value => string.Equals(value, ".fm", StringComparison.OrdinalIgnoreCase));
        var locations = values.Where(value => value == string.Empty || value != null && Path.IsPathFullyQualified(value)).ToArray();
        if (locations.Length != 1)
            return null;
        var directory = locations[0];
        var name = values.Single(value => value != directory && value != extension);
        if (string.IsNullOrWhiteSpace(name) || Path.GetFileName(name) != name ||
            name != name.TrimEnd(' ', '.') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return null;
        // The local saves list leaves the directory empty and uses the file browser's current location.
        return directory.Length == 0 ? name + extension : ResolveInDirectory(directory, name + extension);
    }

    internal static string Identify(IEnumerable<string> values, IEnumerable<string> browserLocations = null)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasAbsolutePath = false;
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value) || string.Equals(value, ".fm", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetExtension(value), ".fm", StringComparison.OrdinalIgnoreCase))
                continue;
            if (Path.IsPathFullyQualified(value))
            {
                hasAbsolutePath = true;
                if (File.Exists(value))
                    files.Add(Path.GetFullPath(value));
            }
            else if (IsRelativeSavePath(value))
                names.Add(value);
        }
        // Some versions supply only the selected file name. Use only the locations supplied by their own file browser.
        if (!hasAbsolutePath && names.Count == 1)
        {
            var name = names.Single();
            var locations = browserLocations?.ToArray() ?? Array.Empty<string>();
            var preferred = locations.Length == 0 ? null : ResolveInDirectory(locations[0], name);
            foreach (var directory in locations)
            {
                if (ResolveInDirectory(directory, name) is { } candidate)
                    files.Add(candidate);
            }
            // The browser's default directory can disqualify a match but cannot supply a match on its own.
            if (preferred == null)
                return null;
        }
        return files.Count == 1 ? files.Single().ToUpperInvariant() : null;
    }

    internal static bool IsRelativeSavePath(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || Path.IsPathRooted(value) ||
            !string.Equals(Path.GetExtension(value), ".fm", StringComparison.OrdinalIgnoreCase))
            return false;
        return value.Split(new[] { '/', '\\' }).All(segment => segment == "." ||
            segment.Length > 0 && segment == segment.TrimEnd(' ', '.') && segment.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    internal static string ResolveInDirectory(string directory, string relativeSavePath)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory) || !Directory.Exists(directory) ||
            !IsRelativeSavePath(relativeSavePath))
            return null;
        var candidate = Path.GetFullPath(relativeSavePath, directory);
        var root = Path.GetFullPath(directory);
        if (!Path.EndsInDirectorySeparator(root))
            root += Path.DirectorySeparatorChar;
        return candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(candidate) ? candidate : null;
    }

    internal void Loading(string identity, bool currentlyInWorld)
    {
        Generation++;
        saving = null;
        selected = SaveFileVersion.Read(identity);
        pending = true;
        awaitingLoadResult = true;
        leftWorld = !currentlyInWorld;
    }

    internal void Failed()
    {
        ReportLoadResult(false);
        ClearPending();
    }

    private void ClearPending()
    {
        pending = false;
        selected = null;
    }

    private void ReportLoadResult(bool loaded)
    {
        if (!awaitingLoadResult) return;
        awaitingLoadResult = false;
        LoadResult?.Invoke(loaded);
    }

    internal void ConfirmLoaded()
    {
        ReportLoadResult(true);
        if (pending)
            leftWorld = true;
    }

    internal bool ShouldPollCommentary(bool enabled, bool? inWorld, bool atMenu)
    {
        if (inWorld.HasValue) Observe(inWorld.Value, atMenu);
        return enabled;
    }

    internal bool Observe(bool inWorld, bool atMenu)
    {
        if (!inWorld)
        {
            leftWorld = true;
            if (!atMenu || !hasLoadedCareer)
                return false;
            hasLoadedCareer = false;
            active = null;
            saving = null;
            CareerVersion = null;
            Generation++;
            return true;
        }
        if (!pending || !leftWorld)
            return false;
        hasLoadedCareer = true;
        active = selected;
        CareerVersion = selected;
        PreviousSavedVersion = null;
        Generation++;
        ClearPending();
        return true;
    }
}
