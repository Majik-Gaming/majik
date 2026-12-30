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
    private const string Tapped = "destroy all tapped creatures";
    private const string Other = "destroy all other creatures";
    private const string Exile = "exile all creatures";
    private const string ExileNightmares = "exile all Nightmares";
    private const string Opposing = "destroy all creatures your opponents control";
    private const string CannotRegenerate = "destroy all nonland permanents. They can't be regenerated";
    private const string Bounded = "exile each creature with mana value 2 or less";
    private const string Goblins = "destroy all Goblins";
    private const string Victim = "Sweep creature fixture";
    private const string Survivor = "Sweep creature survivor";

    internal override IReadOnlyList<string> Words =>
        [SelfCyclingInAGameTests.Sweep, Lands, Tapped, Other, Exile, Opposing, CannotRegenerate, Bounded];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words is Lands or SelfCyclingInAGameTests.Sweep)
        {
            PutVictims(game, you, words);
            return;
        }

        var foe = game.Players.Last(player => player != you);
        if (words is ExileNightmares or Goblins)
        {
            var subtype = words == Goblins ? CardSubtype.Goblin : CardSubtype.Nightmare;
            Creature(game, you, Victim, "{2}", subtype);
            Creature(game, foe, Victim, "{2}", subtype);
            Creature(game, foe, Survivor, "{2}");
            return;
        }

        var survivor = words == Opposing ? you : foe;
        var victim = Creature(game, foe, Victim, "{2}");
        if (words == CannotRegenerate) ((Creature)victim).AddRegenerationShield();
        if (words is Tapped or Opposing or Bounded) Creature(game, survivor, Survivor, "{3}");
    }

    private static Permanent Creature(TestGame game, Player owner, string name, string mana, CardSubtype? subtype = null)
    {
        var definition = CardDefinition.Creature(name, mana, 1, 4);
        if (subtype is { } kind) definition.WithSubtype(kind);
        return (Permanent)game.Place(owner, DefinitionBuild.Build(definition.Build(), owner));
    }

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
        if (words is not (Lands or SelfCyclingInAGameTests.Sweep))
        {
            var board = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView).OfType<Permanent>().ToArray();
            var group = board.Where(card => card.Name == Victim).ToArray();
            Assert.Equal(words is ExileNightmares or Goblins ? 2 : 1, group.Length);
            // An attacking seat may have untapped since Arrange. Tap the witness at the resolution boundary.
            if (words == Tapped) Assert.Single(group).Tap();
            var survivor = board.SingleOrDefault(card => card.Name == Survivor);
            var destination = words is Exile or ExileNightmares or Bounded ? ZoneType.Exile : ZoneType.Graveyard;
            return times =>
            {
                Assert.All(group, victim => Assert.Equal(times == 0 ? ZoneType.Battlefield : destination, victim.Zone));
                if (survivor is not null) Assert.Equal(ZoneType.Battlefield, survivor.Zone);
            };
        }

        var victims = game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .Where(card => words == Lands ? card.HasType(CardType.Land)
                : card.Name is "Sweep fixture" or "Fixture Trinket").ToArray();
        if (words == Lands) Assert.True(victims.Length >= 2);
        else Assert.Equal(3, victims.Length);
        return times => Assert.All(victims, victim => Assert.Equal(
            times == 0 ? ZoneType.Battlefield : ZoneType.Graveyard, victim.Zone));
    }
}
