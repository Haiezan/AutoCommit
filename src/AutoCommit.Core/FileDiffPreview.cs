using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace AutoCommit.Core;

public sealed class FileDiffPreview
{
    public string Path { get; }
    public string Text { get; }

    private FileDiffPreview(string path, string text) { Path = path; Text = text; }

    public static IReadOnlyList<FileDiffPreview> FromSnapshot(ChangeSnapshot snapshot)
    {
        var result = new List<FileDiffPreview>(snapshot.Files.Count);
        var patches = snapshot.TfvcChanges == null ? SplitGitPatch(snapshot) : null;
        for (var i = 0; i < snapshot.Files.Count; i++) {
            var path = snapshot.Files[i].Path;
            string text;
            if (snapshot.TfvcChanges != null && i < snapshot.TfvcChanges.Count) {
                using var writer = new StringWriter();
                snapshot.TfvcChanges[i].WriteTo(writer);
                text = writer.ToString();
            } else if (patches != null && patches.TryGetValue(path, out var patch)) {
                text = patch.ToString();
            } else {
                text = snapshot.DiffIsPartial ? "本次预览已截断，未包含此文件的差异正文。" : "本次快照仅包含此文件的变更信息。";
            }
            result.Add(new FileDiffPreview(path, text));
        }
        return result;
    }

    private static Dictionary<string, StringBuilder> SplitGitPatch(ChangeSnapshot snapshot)
    {
        var diff = snapshot.Diff;
        var patches = new Dictionary<string, StringBuilder>(StringComparer.Ordinal);
        const string section = @"^(?:diff --git (?<names>[^\n]*)|Submodule (?<module>[^\n]+?) [0-9a-f]+\.{2,3}[0-9a-f]+[^\n]*)";
        var header = Regex.Match(diff, section, RegexOptions.Multiline);
        string? submodule = null;
        while (header.Success && header.Index + header.Length < diff.Length) {
            var next = header.NextMatch();
            var end = next.Success ? next.Index : diff.Length;
            var patch = diff.Substring(header.Index, end - header.Index);
            var moduleHeader = header.Groups["module"];
            var names = header.Groups["names"].Value;
            if (names.IndexOf('"') >= 0) names = Regex.Replace(names, @"""(?:\\.|[^""\\])*""", m => UnquoteGitPath(m.Value));
            string? path;
            if (moduleHeader.Success) {
                path = UnquoteGitPath(moduleHeader.Value);
                if (submodule == null || !path.StartsWith(submodule + "/", StringComparison.Ordinal)) submodule = path;
                path = submodule;
            } else if (submodule != null && names.StartsWith("a/" + submodule + "/", StringComparison.Ordinal)) {
                // Nested rename/copy metadata uses paths relative to the submodule.
                path = submodule;
            } else {
                submodule = null;
                path = GitDestination(names, patch);
            }
            if (path != null) {
                // A type change or an expanded submodule can contain several patch sections.
                if (!patches.TryGetValue(path, out var body)) patches.Add(path, body = new StringBuilder());
                body.Append(patch);
                if (!next.Success && snapshot.DiffIsPartial) body.Append("\n（本次预览在此处截断）");
            }
            header = next;
        }
        return patches;
    }

    private static string? GitDestination(string names, string patch)
    {
        // Ordinary changes have identical header paths apart from a/ and b/.
        // Splitting in the middle also handles unquoted paths containing spaces or " b/".
        var middle = names.Length / 2;
        if (names.Length % 2 == 1 && names[middle] == ' ') {
            var oldPath = names.Substring(0, middle);
            var newPath = names.Substring(middle + 1);
            if (oldPath.StartsWith("a/", StringComparison.Ordinal) && newPath.StartsWith("b/", StringComparison.Ordinal) &&
                string.Equals(oldPath.Substring(2), newPath.Substring(2), StringComparison.Ordinal)) return newPath.Substring(2);
        }
        // Renames and copies record the destination separately, including metadata-only changes.
        var destination = Regex.Match(patch, @"^(?:rename|copy) to ([^\n]+)\n", RegexOptions.Multiline);
        return destination.Success ? UnquoteGitPath(destination.Groups[1].Value) : null;
    }

    private static string UnquoteGitPath(string path)
    {
        if (path.Length < 2 || path[0] != '"' || path[path.Length - 1] != '"') return path;
        return Regex.Replace(path.Substring(1, path.Length - 2), @"(?:\\[0-7]{3})+|\\.", match => {
            var value = match.Value;
            if (value.Length == 2) return Regex.Unescape(value);
            var bytes = new byte[value.Length / 4];
            for (var i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(value.Substring(4 * i + 1, 3), 8);
            return Encoding.UTF8.GetString(bytes);
        });
    }
}
