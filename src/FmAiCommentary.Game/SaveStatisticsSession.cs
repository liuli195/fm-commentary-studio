using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;

namespace FmAiCommentary;

internal sealed class SaveStatisticsSession
{
    private bool pending;
    private bool leftWorld;
    private string selected;
    private Func<string> resolveAfterLoad;
    internal string Active { get; private set; }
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

    internal static string Identify(IEnumerable<string> values, IEnumerable<string> browserLocations = null,
        IEnumerable<string> previousSavePaths = null)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasAbsolutePath = false;
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value) || !string.Equals(Path.GetExtension(value), ".fm", StringComparison.OrdinalIgnoreCase))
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
            var matchedPreference = false;
            if (name == Path.GetFileName(name) && previousSavePaths != null)
            {
                foreach (var path in previousSavePaths)
                {
                    if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !File.Exists(path) ||
                        !MatchesSelectedFileName(name, path))
                        continue;
                    files.Add(Path.GetFullPath(path));
                    matchedPreference = true;
                }
            }
            // The browser's default directory can disqualify a match but cannot supply a match on its own.
            if (preferred == null && !matchedPreference)
                return null;
        }
        return files.Count == 1 ? files.Single().ToUpperInvariant() : null;
    }

    internal static string[] ReadPreviousSavePaths(string preferencesRoot, DateTime? writtenSinceUtc = null)
    {
        if (string.IsNullOrWhiteSpace(preferencesRoot) || !Directory.Exists(preferencesRoot))
            return Array.Empty<string>();
        try
        {
            var current = new DirectoryInfo(preferencesRoot).EnumerateDirectories("version *")
                .Where(directory => (directory.Attributes & FileAttributes.ReparsePoint) == 0)
                .Select(directory => (directory, version: int.TryParse(directory.Name["version ".Length..], out var version) ? version : -1))
                .Where(candidate => candidate.version >= 0).OrderByDescending(candidate => candidate.version).FirstOrDefault().directory;
            if (current == null)
                return Array.Empty<string>();
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 8192, XmlResolver = null };
            var paths = new List<string>();
            foreach (var name in new[] { "last_saved_game.xml", "last_saved_career.xml", "last_saved_career_like.xml" })
            {
                var path = Path.Combine(current.FullName, name);
                if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    continue;
                if (writtenSinceUtc is { } since)
                {
                    var written = File.GetLastWriteTimeUtc(path);
                    if (written < since || written > DateTime.UtcNow)
                        continue;
                }
                using var reader = XmlReader.Create(path, settings);
                var doc = new XmlDocument { XmlResolver = null };
                doc.Load(reader);
                if (doc.SelectSingleNode("/record/string[@id='value']/@value")?.Value is { } value)
                    paths.Add(value);
            }
            return paths.ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or XmlException)
        {
            return Array.Empty<string>();
        }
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

    internal void Loading(string identity, bool currentlyInWorld, Func<string> resolveAfterLoad = null)
    {
        selected = identity;
        this.resolveAfterLoad = resolveAfterLoad;
        pending = true;
        leftWorld = !currentlyInWorld;
    }

    internal void Failed()
    {
        pending = false;
        selected = null;
        resolveAfterLoad = null;
    }

    internal bool Observe(bool inWorld, bool atMenu)
    {
        if (!inWorld)
        {
            leftWorld = true;
            if (!atMenu || Active == null)
                return false;
            Active = null;
            Generation++;
            return true;
        }
        if (!pending || !leftWorld)
            return false;
        Active = selected ?? resolveAfterLoad?.Invoke();
        Generation++;
        Failed();
        return true;
    }
}
