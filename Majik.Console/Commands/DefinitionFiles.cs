using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions.Storage;

namespace Majik.Console.Commands;

/// <summary>The generated definition directory and the output contract shared by both commands.</summary>
internal sealed partial class DefinitionFiles(string folder, DefinitionForm form)
{
    internal readonly record struct Existing(string Name, string Path, byte[] Bytes);

    internal DefinitionForm Form => form;

    internal string PathOf(string key) => Path.Combine(folder, key + DefinitionOutput.Suffix(form));
    internal byte[] Write(GeneratedCard card) => DefinitionOutput.Bytes(card, form);

    [GeneratedRegex(@"public const string CardName = ""((?:\\.|[^""\\])*)"";")]
    private static partial Regex CardNameLine();

    [GeneratedRegex(@"(?m)^public static partial class (\w+)\r?$")]
    private static partial Regex ClassLine();

    internal IReadOnlyDictionary<string, Existing> Scan()
    {
        var byName = new Dictionary<string, Existing>(StringComparer.Ordinal);
        if (!Directory.Exists(folder)) return byName;
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var registered = GeneratedCardInventory.Entries.ToDictionary(entry => entry.ClassKey,
            entry => entry.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal))
        {
            var file = Path.GetFileName(path);
            if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                && !file.EndsWith(DefinitionOutput.DataSuffix, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!file.EndsWith(DefinitionOutput.Suffix(form), StringComparison.Ordinal))
                throw new FormatException($"{file}: expected only {DefinitionOutput.Suffix(form)} files; the folder has mixed or invalid forms. "
                    + "A branch from before a format switch is converted as docs/reference/definition-cutover.md says");
            var key = file[..^DefinitionOutput.Suffix(form).Length];
            if (!keys.Add(key)) throw new FormatException($"{file}: duplicate class key '{key}'");
            var data = File.ReadAllBytes(path);
            string name;
            try
            {
                name = form == DefinitionForm.Data ? ReadName(key, data) : ReadCSharpName(key, data);
                if (registered.TryGetValue(key, out var owner) && owner != name)
                    throw new FormatException($"class '{key}' belongs to '{owner}', but the file names '{name}'");
                if (!byName.TryAdd(name, new(name, path, data)))
                    throw new FormatException($"duplicate definition of '{name}' (also in {Path.GetFileName(byName[name].Path)})");
            }
            catch (Exception error) when (error is FormatException or JsonException)
            {
                throw new FormatException($"{file}: {error.Message}", error);
            }
        }
        return byName;
    }

    private static string ReadName(string key, byte[] bytes)
    {
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 64 });
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("name", out var property)
            || property.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(property.GetString()))
            throw new FormatException("expected a definition envelope with a card name");
        var name = property.GetString()!;
        // Regeneration owns the payload. A record shape removed from the engine can still have its file refreshed.
        DefinitionPackWriter.CheckText(new(key, name, bytes));
        return name;
    }

    private static string ReadCSharpName(string key, byte[] bytes)
    {
        var source = Encoding.UTF8.GetString(bytes);
        var classes = ClassLine().Matches(source);
        var names = CardNameLine().Matches(source);
        if (classes.Count != 1 || classes[0].Groups[1].Value != key || names.Count != 1
            || !source.TrimStart('\uFEFF').StartsWith(DefinitionSource.Header, StringComparison.Ordinal))
            throw new FormatException($"expected generated class '{key}' with one CardName declaration");
        return Regex.Unescape(names[0].Groups[1].Value);
    }

    internal static void Store(string target, byte[] bytes, string? previous)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var caseOnly = string.Equals(previous, target, StringComparison.OrdinalIgnoreCase);
        try
        {
            File.WriteAllBytes(temporary, bytes);
            if (caseOnly) File.Move(previous!, target);
            try { File.Move(temporary, target, overwrite: true); }
            catch (Exception error) when (caseOnly && error is IOException or UnauthorizedAccessException)
            {
                File.Move(target, previous!);
                throw;
            }
            if (previous is not null && !caseOnly)
            {
                try { File.Delete(previous); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    File.Delete(target);
                    throw;
                }
            }
        }
        finally { File.Delete(temporary); }
    }

    internal void ValidateTargets(IEnumerable<GeneratedCard> cards, IReadOnlyDictionary<string, Existing> existing)
    {
        var owners = existing.Values.ToDictionary(file => file.Path, file => file.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var card in cards)
        {
            var target = PathOf(card.ClassName);
            if (owners.TryGetValue(target, out var owner) && owner != card.Card)
                throw new FormatException($"{Path.GetFileName(target)}: '{owner}' and '{card.Card}' share a file");
            owners[target] = card.Card;
        }
    }

    internal static string? RepositoryRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (var folder = new DirectoryInfo(start); folder is not null; folder = folder.Parent)
                if (IsEngineRoot(folder)) return folder.FullName;
        return null;
    }

    private static bool IsEngineRoot(DirectoryInfo path) => File.Exists(Path.Combine(path.FullName, "Majik.sln"));

    // Resolve ancestors as well as the destination so a symlink or junction cannot route an export into a checkout.
    internal static bool IsOutsideRepository(string folder)
    {
        var parents = new Stack<DirectoryInfo>();
        for (var path = new DirectoryInfo(folder); path is not null; path = path.Parent)
        {
            if (IsEngineRoot(path)) return false;
            parents.Push(path);
        }
        var physical = parents.Pop();
        while (parents.TryPop(out var next))
        {
            var candidate = new DirectoryInfo(Path.Combine(physical.FullName, next.Name));
            physical = candidate.Exists ? candidate.ResolveLinkTarget(returnFinalTarget: true) as DirectoryInfo ?? candidate : candidate;
            for (var path = physical; path is not null; path = path.Parent)
                if (IsEngineRoot(path)) return false;
        }
        return true;
    }
}
