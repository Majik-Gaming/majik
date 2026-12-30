using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.Tests.CardData;

/// <summary>A card with its as-enters choice already written, for a test that is not about making it (CR 614.12).</summary>
internal static class EntryChoices
{
    internal static Land Cavern(Player owner, CardSubtype? type = null)
    {
        var land = (Land)NamedCardFactory.Create("Cavern of Souls", owner);
        if (type is { } chosen) CreatureTypes.Write(land, chosen);
        return land;
    }
}
