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
            else if (!Path.IsPathRooted(value) && Path.GetFileName(value) == value)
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

    private static string ResolveInDirectory(string directory, string name)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory) || !Directory.Exists(directory))
            return null;
        var candidate = Path.Combine(directory, name);
        return File.Exists(candidate) ? Path.GetFullPath(candidate) : null;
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
