using System.Text.Json;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions.Storage;

namespace Majik.Console.Commands;

internal enum DefinitionForm { CSharp, Data }

/// <summary>The generated definition directory and the output contract shared by both commands.</summary>
internal sealed partial class DefinitionFiles(string folder, DefinitionForm form)
{
    internal const DefinitionForm ActiveForm = DefinitionForm.CSharp;
    internal const string DirectoryPath = "Majik.Core/CardData/Defined/Generated";
    internal const string DataSuffix = ".def.json";

    internal readonly record struct Existing(string Name, string Path, byte[] Bytes);

    internal static string Suffix(DefinitionForm format) => format == DefinitionForm.Data ? DataSuffix : ".cs";
    internal static byte[] Bytes(GeneratedCard card, DefinitionForm format) => format == DefinitionForm.Data
        ? DefinitionText.Write(card.ClassName, card.Definition)
        : DefinitionSource.WriteBytes(card);

    internal string PathOf(string key) => Path.Combine(folder, key + Suffix(form));
    internal byte[] Write(GeneratedCard card) => Bytes(card, form);

    [GeneratedRegex(@"public const string CardName = ""((?:\\.|[^""\\])*)"";")]
    private static partial Regex CardNameLine();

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
                && !file.EndsWith(DataSuffix, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!file.EndsWith(Suffix(form), StringComparison.Ordinal))
                throw new FormatException($"{file}: expected only {Suffix(form)} files; the folder has mixed or invalid forms");
            var key = file[..^Suffix(form).Length];
            if (!keys.Add(key)) throw new FormatException($"{file}: duplicate class key '{key}'");
            var data = File.ReadAllBytes(path);
            string name;
            try
            {
                name = form == DefinitionForm.Data ? ReadName(key, data) : ReadCSharpName(path);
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
        _ = DefinitionText.Read(bytes, key, name);
        return name;
    }

    private static string ReadCSharpName(string path)
    {
        var match = CardNameLine().Matches(File.ReadAllText(path));
        if (match.Count != 1) throw new FormatException("expected one CardName declaration");
        return Regex.Unescape(match[0].Groups[1].Value);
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

    // Resolve ancestors as well as the destination so a symlink or junction cannot route an export into a checkout.
    internal static bool IsOutsideRepository(string folder)
    {
        var parents = new Stack<DirectoryInfo>();
        for (var path = new DirectoryInfo(folder); path is not null; path = path.Parent)
        {
            if (HasGit(path)) return false;
            parents.Push(path);
        }
        var physical = parents.Pop();
        while (parents.TryPop(out var next))
        {
            var candidate = new DirectoryInfo(Path.Combine(physical.FullName, next.Name));
            physical = candidate.Exists ? candidate.ResolveLinkTarget(returnFinalTarget: true) as DirectoryInfo ?? candidate : candidate;
            for (var path = physical; path is not null; path = path.Parent)
                if (HasGit(path)) return false;
        }
        return true;

        static bool HasGit(DirectoryInfo path)
        {
            var marker = Path.Combine(path.FullName, ".git");
            return File.Exists(marker) || Directory.Exists(marker);
        }
    }
}
