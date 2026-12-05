using System.Diagnostics;
using System.Text.Json;

namespace XSkillSpeak.Core;

public sealed class PresetRevisionException(string message) : InvalidOperationException(message);

public sealed class PresetStore(string path)
{
    public string Path { get; } = System.IO.Path.GetFullPath(path);
    private string CatalogPath => Path + ".catalog.json";

    public PresetDocument Read()
    {
        var document = ReadJson<PresetDocument>(Path) ?? new();
        PresetFormat.Validate(document);
        return document;
    }

    public GameCatalog? ReadCatalog() => ReadJson<GameCatalog>(CatalogPath);
    public void WriteCatalog(GameCatalog catalog) => WriteJson(CatalogPath, catalog);

    public PresetDocument Update(Func<PresetDocument, PresetDocument> edit, long? expectedRevision = null)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        using var held = AcquireLock(Path + ".lock");
        var before = Read();
        if (expectedRevision is not null && expectedRevision != before.Revision)
            throw new PresetRevisionException($"Presets changed on disk (now revision {before.Revision}). Reload before applying this edit.");

        var after = edit(before) with { Revision = checked(before.Revision + 1) };
        PresetFormat.Validate(after);
        WriteJson(Path, after);
        return after;
    }

    public static T Parse<T>(string json) where T : class =>
        JsonSerializer.Deserialize<T>(json, PresetFormat.Json) ?? throw new InvalidDataException("JSON document is empty.");

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, PresetFormat.Json);

    private static T? ReadJson<T>(string path) where T : class
    {
        try
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return JsonSerializer.Deserialize<T>(input, PresetFormat.Json)
                ?? throw new InvalidDataException("JSON document is empty.");
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private static void WriteJson<T>(string path, T value)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                JsonSerializer.Serialize(output, value, PresetFormat.Json);

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static FileStream AcquireLock(string lockPath)
    {
        var timeout = Stopwatch.StartNew();
        while (true)
        {
            try { return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException ex) when (timeout.ElapsedMilliseconds < 750 && (ex.HResult & 0xffff) is 32 or 33 or 11)
            {
                Thread.Sleep(20);
            }
        }
    }
}

public static class PresetTree
{
    public static IEnumerable<PresetNode> Traverse(IEnumerable<PresetNode> nodes, bool activeOnly = false)
    {
        foreach (var node in nodes)
        {
            if (activeOnly && !node.Enabled) continue;
            yield return node;
            foreach (var child in Traverse(node.Children, activeOnly))
                yield return child;
        }
    }

    public static PresetNode? Find(PresetDocument document, Guid id) =>
        Traverse(document.Roots).FirstOrDefault(node => node.Id == id);

    public static PresetNode Require(PresetDocument document, Guid id) =>
        Find(document, id) ?? throw new InvalidDataException($"Preset {id} was not found.");

    public static PresetDocument Add(PresetDocument document, Guid? parent, PresetNode node)
    {
        if (parent is null) return document with { Roots = [.. document.Roots, node] };
        var group = Find(document, parent.Value);
        if (group is null)
            throw new InvalidDataException($"Parent preset {parent} was not found. Choose a destination ID from the preset list.");
        if (group.Kind == NodeKind.Trigger)
            throw new InvalidDataException("A trigger cannot contain presets. Choose a group or theme as the parent.");
        return document with
        {
            Roots = Rewrite(document.Roots, parent.Value, item => item with { Children = [.. item.Children, node] })
        };
    }

    public static PresetDocument Edit(PresetDocument document, Guid id, Func<PresetNode, PresetNode> edit)
    {
        Require(document, id);
        return document with { Roots = Rewrite(document.Roots, id, edit) };
    }

    public static PresetDocument Remove(PresetDocument document, Guid id)
    {
        Require(document, id);
        return document with { Roots = Rewrite(document.Roots, id, _ => null) };
    }

    public static PresetDocument Move(PresetDocument document, Guid id, Guid? parent)
    {
        var node = Require(document, id);
        if (parent is { } target && Traverse([node]).Any(child => child.Id == target))
            throw new InvalidDataException("A preset cannot be moved inside itself.");
        return Add(Remove(document, id), parent, node);
    }

    public static PresetDocument Reorder(PresetDocument document, Guid id, int shift)
    {
        Require(document, id);
        return document with { Roots = ReorderSiblings(document.Roots, id, shift) };
    }

    public static PresetNode WithNewIds(PresetNode node) => node with
    {
        Id = Guid.NewGuid(),
        Children = node.Children.Select(WithNewIds).ToArray()
    };

    private static PresetNode[] Rewrite(PresetNode[] nodes, Guid id, Func<PresetNode, PresetNode?> edit) =>
        nodes.Select(node => node.Id == id ? edit(node) : node.Children.Length > 0
                ? node with { Children = Rewrite(node.Children, id, edit) }
                : node)
            .OfType<PresetNode>().ToArray();

    private static PresetNode[] ReorderSiblings(PresetNode[] nodes, Guid id, int shift)
    {
        var index = Array.FindIndex(nodes, node => node.Id == id);
        if (index < 0)
            return nodes.Select(node => node with { Children = ReorderSiblings(node.Children, id, shift) }).ToArray();

        var reordered = (PresetNode[])nodes.Clone();
        var destination = Math.Clamp(index + shift, 0, nodes.Length - 1);
        (reordered[index], reordered[destination]) = (reordered[destination], reordered[index]);
        return reordered;
    }
}
