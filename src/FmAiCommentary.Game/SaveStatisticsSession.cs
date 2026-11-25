using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FmAiCommentary;

internal sealed class SaveStatisticsSession
{
    private bool pending;
    private bool leftWorld;
    private string selected;
    internal string Active { get; private set; }
    internal long Generation { get; private set; }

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

    internal static string Identify(IEnumerable<string> values, IEnumerable<string> browserLocations = null)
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
        if (!hasAbsolutePath && names.Count == 1 && browserLocations != null)
        {
            var name = names.Single();
            var locations = browserLocations.ToArray();
            // The default location can rule out ambiguity but cannot stand in for the browser's current location.
            if (locations.Length == 0 || ResolveInDirectory(locations[0], name) == null)
                return null;
            foreach (var directory in locations)
            {
                if (ResolveInDirectory(directory, name) is { } candidate)
                    files.Add(candidate);
            }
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
        selected = identity;
        pending = true;
        leftWorld = !currentlyInWorld;
    }

    internal void Failed()
    {
        pending = false;
        selected = null;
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
        Active = selected;
        Generation++;
        Failed();
        return true;
    }
}
