using System.IO;
using Yacr.Core;

namespace Yacr.App.Help;

/// <summary>The documents behind the Help menu.</summary>
public static class HelpDocs
{
    public static readonly (string Title, string File)[] All =
    {
        ("Quick Start", "QUICKSTART.md"),
        ("Readme", "README.md"),
        ("Inline Tags reference", "InlineTags.md"),
    };

    /// <summary>The app root's copy when there is one (edits show up
    /// without a rebuild), else the copy beside the exe.</summary>
    public static string PathFor(AppPaths paths, string file)
    {
        string atRoot = Path.Combine(paths.Root, file);
        return File.Exists(atRoot) ? atRoot : Path.Combine(AppContext.BaseDirectory, file);
    }

    public static string TitleFor(string path)
    {
        string name = Path.GetFileName(path);
        foreach (var (title, file) in All)
        {
            if (string.Equals(file, name, StringComparison.OrdinalIgnoreCase)) return title;
        }
        return name;
    }

    /// <summary>Split a relative link into its file and anchor parts.</summary>
    public static (string File, string? Anchor) SplitLink(string url)
    {
        int hash = url.IndexOf('#');
        return hash < 0 ? (url, null) : (url[..hash], url[(hash + 1)..]);
    }

    /// <summary>Links in the document at <paramref name="path"/> that
    /// lead nowhere: an anchor with no heading, or a missing file.</summary>
    public static List<string> BrokenLinks(string path)
    {
        var cache = new Dictionary<string, RenderedMarkdown>(StringComparer.OrdinalIgnoreCase);
        RenderedMarkdown Load(string file)
        {
            if (!cache.TryGetValue(file, out var rendered))
                cache[file] = rendered = MarkdownRenderer.Render(File.ReadAllText(file), _ => { });
            return rendered;
        }

        var broken = new List<string>();
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        foreach (string url in Load(path).Links)
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out _)) continue;       // web links are not checked
            var (file, anchor) = SplitLink(url);
            string target = file.Length == 0 ? path : Path.Combine(folder, file);
            if (!File.Exists(target) || (anchor != null && !Load(target).Anchors.ContainsKey(anchor)))
                broken.Add(url);
        }
        return broken;
    }
}
