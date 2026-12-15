using Majik.Core.Api.Tests.Families;
using Majik.Core.CardText;

namespace Majik.Core.Api.Tests.Catalog;

/// <summary>
/// The last four columns of <c>families.tsv</c> (#6172): what a family says about itself, read from the code. Nothing here
/// is written by hand, so a family added, renamed or removed in the code changes its row and no document.
/// </summary>
internal static class FamilyColumns
{
    /// <summary>What the row shows for a family no reader registers (<c>candidate</c>, <c>unique</c>, a name only a record cites).</summary>
    public const string None = "-";

    public sealed record Columns(string Rules, string Partitions, string Reader, string Games);

    /// <summary>The columns of a family by the name a citation gives it (so <c>treasure</c> finds the reader that cites under it).</summary>
    public static Func<string, Columns> Of(IReadOnlyList<WholeLineFamily> readers, IEnumerable<Type> gameClasses)
    {
        // A citation alias can also be another reader's name. That row belongs to the reader registered under the name.
        var byName = readers.ToDictionary(reader => reader.Name, StringComparer.Ordinal);
        foreach (var reader in readers)
            foreach (var name in reader.CitationNames)
                byName.TryAdd(name, reader);
        var games = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var type in gameClasses)
            foreach (var family in FamilyLines.DeclaredFamilies(type))
                games.TryAdd(family, type.Name);
        return name => byName.TryGetValue(name, out var reader)
            ? new Columns(string.Join("; ", reader.Info.Rules), string.Join("; ", reader.Info.Partitions),
                reader.GetType().Name, games.GetValueOrDefault(reader.Name, None))
            : new Columns(None, None, None, None);
    }
}
