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

    internal static string Identify(IEnumerable<string> values)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value) ||
                !string.Equals(Path.GetExtension(value), ".fm", StringComparison.OrdinalIgnoreCase) || !File.Exists(value))
                continue;
            files.Add(Path.GetFullPath(value));
        }
        return files.Count == 1 ? files.Single().ToUpperInvariant() : null;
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
