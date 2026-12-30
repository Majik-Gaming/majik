using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ControlledDistinctNamesConditionGame : TriggerConditionGame
{
    internal override string Id => "controlled-distinct-names";
    internal override IReadOnlyList<string> Texts => ["you control three or more lands with different names"];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        Remove(game, you, card => card.HasType(CardType.Land));
        game.Place(you, "Swamp");
        game.Place(you, "Swamp");
        game.Place(you, "Wastes");
        if (met) game.Place(you, "Mountain");
    }
}
