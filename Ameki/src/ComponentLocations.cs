using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal static class ComponentLocations
{
    public static string ProductRoot
    {
        get { return Directory.GetParent(AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)).FullName; }
    }

    public static IEnumerable<string> Nearby()
    {
        string root = ProductRoot;
        yield return root;
        // Only the product directory and two levels of explicitly colocated programs.
        // Imported directory names are deliberately independent of the project name.
        var dirs = Children(root).Where(path => !new[] { "Hazel", "viridis", "ameki" }
            .Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)).ToArray();
        foreach (var dir in dirs) yield return dir;
        foreach (var path in dirs.SelectMany(Children).Take(128)) yield return path;
    }

    private static IEnumerable<string> Children(string dir)
    {
        try
        {
            return new DirectoryInfo(dir).GetDirectories().Where(item =>
                (item.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden)) == 0 &&
                item.Name != "node_modules" && item.Name != ".venv" && item.Name != "state" && item.Name != "data")
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).Take(48).Select(item => item.FullName).ToArray();
        }
        catch (IOException) { return new string[0]; }
        catch (UnauthorizedAccessException) { return new string[0]; }
    }

    public static string LoadPath(string saved)
    {
        if (string.IsNullOrWhiteSpace(saved)) return "";
        if (Path.IsPathRooted(saved)) return Path.GetFullPath(saved);
        string candidate = Path.GetFullPath(Path.Combine(ProductRoot, saved));
        return candidate.StartsWith(ProductRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? candidate : "";
    }

    public static string SavePath(string selected)
    {
        if (string.IsNullOrWhiteSpace(selected)) return "";
        string candidate = Path.GetFullPath(selected);
        string prefix = ProductRoot + Path.DirectorySeparatorChar;
        return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? candidate.Substring(prefix.Length) : candidate;
    }
}
