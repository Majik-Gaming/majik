using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class GreatestConditionGame : TriggerConditionGame
{
    internal override string Id => "greatest";

    internal override IReadOnlyList<string> Texts =>
        ["you control the artifact with the greatest mana value or tied for the greatest mana value"];

    // "You" hold a mana value 3 artifact; another player holds one of 2 when met, of 4 when not.
    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var other = game.Players.First(seat => seat != you);
        Remove(game, you, card => card.HasType(CardType.Artifact));
        Remove(game, other, card => card.HasType(CardType.Artifact));
        Put(game, you, Relic("Fixture Yours", "{3}"));
        Put(game, other, Relic("Fixture Theirs", met ? "{2}" : "{4}"));
    }

    private static CardDefinition Relic(string name, string cost) => CardDefinition.Artifact(name, cost).Build();
}
