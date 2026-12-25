using System.Text;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Catalog;

/// <summary>
/// The refused cards the definition generator would write today (<c>tools/catalog.sh --releasable</c>): every printed line is
/// read whole by a family with a definition form, the card has no factory or definition, and a player's game still refuses it.
/// </summary>
[Trait("NotAGuard", "Opt-in catalog report invoked by tools/catalog.sh")]
public sealed class CatalogReleasableReport
{
    internal const string Header = "card\tclass\tunclaimed lines\trefused because";

    /// <summary>One releasable card. <paramref name="Unclaimed"/> names each rules line that no family would claim for the
    /// card as it is now, with the families that read it: a family that claims only a card with a definition (a station
    /// symbol) stands here until the file is written, and a line a proof leaves out stands here until it is played.</summary>
    internal sealed record Releasable(string Card, IReadOnlyList<string> Unclaimed, string Reason);

    internal static IReadOnlyList<Releasable> Find()
    {
        var found = new List<Releasable>();
        var refused = FamilyCards.Gate();
        foreach (var card in EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue))
        {
            if (card.IsAnotherPrinting || EmbeddedCardRepository.HasFactory(card.Name)
                || !refused.TryGetValue(card.Name, out var reason)) continue;
            if (DefinitionGenerator.Generate(card).Card is not { } generated) continue;
            var unclaimed = new List<string>();
            foreach (var printed in PrintedLines.Of(card).Where(l => l.Number > 0))
            {
                if (FamilyRegistry.LineFamilies.Any(f => f.WouldClaim(card, printed) && !f.NotYet().ContainsKey(card.Name)))
                    continue;
                var readers = generated.Lines.Where(l => l.Line == printed.Number).Select(l => l.Citation).ToList();
                unclaimed.Add($"{printed.Number} ({(readers.Count == 0 ? "no family" : string.Join(", ", readers))})");
            }
            found.Add(new(card.Name, unclaimed, reason));
        }
        return [.. found.OrderBy(r => r.Card, StringComparer.Ordinal)];
    }

    internal static string Format(IReadOnlyList<Releasable> cards)
    {
        var text = new StringBuilder().Append(Header).Append('\n');
        foreach (var card in cards)
            text.Append(card.Card).Append('\t').Append(card.Unclaimed.Count == 0 ? "generate" : "line not claimed").Append('\t')
                .Append(string.Join("; ", card.Unclaimed)).Append('\t').Append(card.Reason.Replace('\t', ' ').Replace('\n', ' '))
                .Append('\n');
        return text.ToString();
    }

    [Fact]
    public void WriteWhenRequested()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_CATALOG_RELEASABLE_OUT") is not { Length: > 0 } path) return;
        File.WriteAllText(path, Format(Find()));
    }
}
