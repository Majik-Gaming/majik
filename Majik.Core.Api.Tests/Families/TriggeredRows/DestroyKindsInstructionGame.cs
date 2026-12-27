using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DestroyKindsInstructionGame : TriggerInstructionGame
{
    internal const string Lands = "destroy all lands";

    internal override string Id => "destroy-kinds";
    internal override IReadOnlyList<string> Words => [SelfCyclingInAGameTests.Sweep, Lands];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        PutVictims(game, you, words);

    internal static Permanent[] PutVictims(TestGame game, Player you, string words)
    {
        var foe = game.Players.First(player => player != you);
        return words == Lands
            ? [(Permanent)game.Place(you, "Plains"), (Permanent)game.Place(foe, "Mountain")]
            : [DestroyTargetInstructionGame.Trinket(game, you),
                Fixture(game, foe, CardType.Enchantment), Fixture(game, foe, CardType.Enchantment, CardType.Artifact)];
    }

    internal static Permanent Fixture(TestGame game, Player owner, CardType type, params CardType[] more)
    {
        var definition = type == CardType.Enchantment ? CardDefinition.Enchantment("Sweep fixture", "{2}")
            : CardDefinition.Artifact("Sweep fixture", "{2}");
        foreach (var extra in more) definition.WithType(extra);
        return (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(definition.Build(), owner));
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var victims = game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .Where(card => card.Name == "Sweep fixture" || card.Name == "Fixture Trinket"
                || words == Lands && card.Name is "Plains" or "Mountain").ToArray();
        Assert.Equal(words == Lands ? 2 : 3, victims.Length);
        return times => Assert.All(victims, victim => Assert.Equal(
            times == 0 ? ZoneType.Battlefield : ZoneType.Graveyard, victim.Zone));
    }
}
