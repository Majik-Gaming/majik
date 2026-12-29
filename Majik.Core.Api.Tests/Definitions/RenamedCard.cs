using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using System.Text.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>A printing outside the repository, with the same characteristics and self-references (CR 201.5c).</summary>
internal sealed class RenamedCard
{
    private readonly List<(string Fresh, string Original)> _names = [];

    internal RenamedCard(CardEntity original)
    {
        var names = new Dictionary<(string, bool), string>();
        var shortNames = new Dictionary<(int Face, string Original), string>();
        string Rename(string full, string types, int index)
        {
            // Distinct prefixes and lengths distinguish the faces, even in a writer that uses CardName[..n].
            var prefix = index == 0 ? "ZzNemoravian" : $"ZzQuillinariath{new string('a', index - 1)}";
            var aliases = Aliases(full, types);
            var renamed = aliases switch
            {
                [] => prefix + " Probeling",
                [var alias] when full.StartsWith(alias, StringComparison.Ordinal) => prefix + ", the Probeling",
                [_] => prefix + " Seldon Probeling",
                [_, _] => prefix + " Seldon Probeling, the Probeling",
                _ => throw new InvalidOperationException($"No test name preserves the aliases of {full}."),
            };
            names[(full, false)] = renamed;
            _names.Add((renamed, full));
            var freshAliases = Aliases(renamed, types);
            if (aliases.Length != freshAliases.Length)
                throw new InvalidOperationException($"The test name {renamed} has different aliases from {full}.");
            foreach (var (originalAlias, freshAlias) in aliases.Zip(freshAliases))
            {
                names.TryAdd((originalAlias, true), freshAlias);
                shortNames.Add((index, originalAlias), freshAlias);
                _names.Add((freshAlias, originalAlias));
            }
            return renamed;
        }

        var freshFaces = original.Faces.Select((face, i) => Rename(face.Name, face.TypeLine ?? "", i)).ToArray();
        var freshName = freshFaces.Length == 0 ? Rename(original.Name, original.TypeLine, 0) : string.Join(" // ", freshFaces);
        if (freshFaces.Length != 0)
        {
            names[(original.Name, false)] = freshName;
            _names.Add((freshName, original.Name));
        }

        string? RenameText(string? printed, int? faceIndex = null)
        {
            if (printed is null) return null;
            string Reference(string name, bool shortened) =>
                shortened && faceIndex is { } i && shortNames.TryGetValue((i, name), out var own)
                    ? own : names.GetValueOrDefault((name, shortened), name);
            // A face resolves its own short name before an identically spelled name of another face.
            if (faceIndex is { } index)
                printed = SelfReference.MarkNames(printed, LineText.IndividualFace(original.Faces[index]), Reference);
            printed = SelfReference.MarkNames(printed, original, Reference);
            // "A card named <this card>" is no reference to the source, so it isn't marked. A new card prints its own name there.
            foreach (var ((full, shortened), renamed) in names)
                if (!shortened)
                    printed = Regex.Replace(printed, $@"(?<=\bnamed ){Regex.Escape(full)}(?![\p{{L}}\p{{N}}]| \p{{Lu}})", _ => renamed, RegexOptions.CultureInvariant);
            return printed;
        }

        Row = CopyPrint(original);
        Row.Name = freshName;
        Row.OracleText = RenameText(original.OracleText);
        Row.Faces = [.. original.Faces.Select((face, i) => face with { Name = freshFaces[i], OracleText = RenameText(face.OracleText, i) })];
    }

    internal CardEntity Row { get; }

    private static string[] Aliases(string name, string types) =>
        [.. SelfReference.ShortForms(name, types).Where(form => form.Shortened).Select(form => form.Name)];

    internal byte[] RestoreData(GeneratedCard card, string classKey)
    {
        // A standalone value writes every name. Restore longer names first so a renamed short name
        // cannot swallow part of the combined or full name.
        var text = Encoding.UTF8.GetString(DefinitionText.WriteValue(typeof(CardDefinition), card.Definition));
        foreach (var (fresh, original) in _names.OrderByDescending(name => name.Fresh.Length))
            text = text.Replace(fresh, JsonEncodedText.Encode(original).ToString(), StringComparison.Ordinal);
        var restored = (CardDefinition)DefinitionText.ReadValue(Encoding.UTF8.GetBytes(text), typeof(CardDefinition))!;
        return DefinitionText.Write(classKey, restored);
    }

    internal static CardEntity CopyPrint(CardEntity row) => new()
    {
        Name = row.Name,
        Layout = row.Layout,
        TypeLine = row.TypeLine,
        ManaCost = row.ManaCost,
        Cmc = row.Cmc,
        OracleText = row.OracleText,
        Power = row.Power,
        Toughness = row.Toughness,
        Loyalty = row.Loyalty,
        PrintedColorsJson = row.PrintedColorsJson,
        ColorIdentity = row.ColorIdentity,
        ColorIndicator = row.ColorIndicator,
        Defense = row.Defense,
        Faces = row.Faces,
        Keywords = row.Keywords,
        ScryfallKeywords = row.ScryfallKeywords,
        FirstReleased = row.FirstReleased,
        JoinedPool = row.JoinedPool,
    };
}
