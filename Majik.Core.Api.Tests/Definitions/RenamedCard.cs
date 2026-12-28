using Majik.Core.CardData;
using Majik.Core.CardText;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>A printing outside the repository, with the same characteristics and self-references (CR 201.5c).</summary>
internal sealed class RenamedCard
{
    private readonly string _className;
    private readonly List<(string Fresh, string Original)> _names = [];
    private readonly List<(int Fresh, int Original)> _prefixes = [];

    internal RenamedCard(CardEntity original)
    {
        _className = DefinitionGenerator.ClassName(original.Name);
        var names = new Dictionary<(string, bool), string>();
        var shortNames = new Dictionary<int, (string Original, string Fresh)>();
        string Rename(string full, string types, int index)
        {
            // Distinct prefixes and lengths distinguish the faces, even in a writer that uses CardName[..n].
            var prefix = index == 0 ? "ZzNemoravian" : $"ZzQuillinariath{new string('a', index - 1)}";
            var shortName = SelfReference.ShortForms(full, types).Where(name => name.Shortened).Select(name => name.Name).SingleOrDefault();
            var renamed = shortName is null ? prefix + " Probeling"
                : full.StartsWith(shortName, StringComparison.Ordinal) ? prefix + ", the Probeling"
                : prefix + " Seldon Probeling";
            names[(full, false)] = renamed;
            _names.Add((renamed, full));
            if (shortName is not null)
            {
                var freshShort = SelfReference.ShortForms(renamed, types).Single(name => name.Shortened).Name;
                names.TryAdd((shortName, true), freshShort);
                shortNames.Add(index, (shortName, freshShort));
                _names.Add((freshShort, shortName));
                if (renamed.StartsWith(freshShort, StringComparison.Ordinal))
                    _prefixes.Add((freshShort.Length, shortName.Length));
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
                shortened && faceIndex is { } i && shortNames.TryGetValue(i, out var own) && own.Original == name
                    ? own.Fresh : names.GetValueOrDefault((name, shortened), name);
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

    internal byte[] RestoreSource(GeneratedCard card)
    {
        var source = Encoding.UTF8.GetString(DefinitionSource.WriteBytes(card with { ClassName = _className }));
        if (_prefixes.Count > 0)
            source = PrefixSlice.Replace(source, match =>
            {
                var length = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                var replacement = _prefixes.Find(prefix => prefix.Fresh == length);
                return replacement == default ? match.Value : Slice(replacement.Original);
            });
        foreach (var (fresh, original) in _names.OrderByDescending(name => name.Fresh.Length))
            source = source.Replace(fresh, DefinitionLiterals.Literal(original)[1..^1], StringComparison.Ordinal);
        return Encoding.UTF8.GetBytes(source);
    }

    private static readonly Regex PrefixSlice = new(@"CardName\[\.\.(\d+)\]", RegexOptions.CultureInvariant);

    private static string Slice(int count) => $"CardName[..{count.ToString(CultureInfo.InvariantCulture)}]";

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
