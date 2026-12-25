using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Api.Tests.Families;

/// <summary>For a spell family's games: a second paragraph "This spell can't be countered." changes nothing they play (its
/// own games counter the spell every way, <see cref="ThisSpellCannotBeCounteredInAGameTests"/>).</summary>
internal static class UncounterableSibling
{
    private static readonly SpellCannotBeCounteredFamily Family = new();

    public static bool Is(CardEntity card, PrintedLine line) => Family.Read(card, line.RecordText) is not null;
}
