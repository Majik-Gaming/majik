using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Cards exiled from graveyards by the shared instructions, read from their printed lines and played in games
/// (CR 404.2, 608.2b, 701.13a).</summary>
[OwnCardRows("the generator writes each replaced card, and one card's two outcomes by what it exiled")]
public sealed class ExileFromGraveyardsInAGameTests
{
    // The card as the generator writes it from its printed lines, beside whatever else is registered for it.
    private static IReadOnlyDictionary<string, CardDefinition> Generated(params string[] names)
    {
        var definitions = new Dictionary<string, CardDefinition>();
        foreach (var name in names)
        {
            var result = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!);
            result.Card.Should().NotBeNull(name + ": " + string.Join(", ", result.Refusals));
            DefinitionSource.Write(result.Card!).Should().NotBeEmpty();
            definitions[name] = result.Card!.Definition;
        }

        return definitions;
    }

    [Theory]
    [InlineData("Grizzly Bears", 1)]
    [InlineData("Lightning Bolt", 0)]
    public async Task ScavengingOoze_ExilesACreatureCard_AndGrows(string name, int reward)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var ooze = (Permanent)game.Place(game.Alice, "Scavenging Ooze");
        var chosen = game.Place(game.Players.Last(), name, ZoneType.Graveyard);
        var other = game.Place(game.Bob, "Elvish Mystic", ZoneType.Graveyard);
        game.AddMana(game.Alice, "G");

        (await game.ActivateAsync(game.Alice, ooze.Abilities.OfType<ActivatedAbility>().Single(), chosen)).Should().BeTrue();
        await game.ResolveAsync();

        chosen.Zone.Should().Be(ZoneType.Exile);
        other.Zone.Should().Be(ZoneType.Graveyard);
        ooze.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(reward);
        game.Alice.LifeTotal.Should().Be(20 + reward);
    }

    [Theory]
    [InlineData("Scavenging Ooze")]
    [InlineData("Cling to Dust")]
    [InlineData("Relic of Progenitus")]
    [InlineData("Scavenger Grounds")]
    [InlineData("Soul-Guide Lantern")]
    [InlineData("Heritage Reclamation")]
    [InlineData("Territorial Kavu")]
    [InlineData("Rest in Peace")]
    public void Generator_WritesTheCardFromItsLines(string name) => Generated(name).Should().ContainKey(name);

    [Fact]
    public async Task ScavengingOoze_AnAbilityLentByAgathasSoulCauldron_GrowsItsBearer()
    {
        using var game = new TestGame();
        var cauldron = (Permanent)game.Place(game.Alice, "Agatha's Soul Cauldron");
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ooze = game.Place(game.Alice, "Scavenging Ooze", ZoneType.Graveyard);
        var chosen = game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
        var exile = cauldron.Abilities.OfType<ActivatedAbility>().Single();
        (await game.ActivateAsync(game.Alice, exile, ooze, bearer)).Should().BeTrue();
        await game.ResolveAsync();
        ooze.Zone.Should().Be(ZoneType.Exile);

        game.AddMana(game.Alice, "G");
        (await game.ActivateAsync(game.Alice, bearer.Abilities.OfType<ActivatedAbility>().Single(), chosen)).Should().BeTrue();
        await game.ResolveAsync();

        chosen.Zone.Should().Be(ZoneType.Exile);
        bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2, "one from the Cauldron and one from the lent ability");
        game.Alice.LifeTotal.Should().Be(21);
    }

    [Fact]
    public async Task ScavengingOoze_TwoActivations_GrowItTwice()
    {
        using var game = new TestGame();
        var ooze = (Permanent)game.Place(game.Alice, "Scavenging Ooze");
        var mine = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var theirs = game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
        var ability = ooze.Abilities.OfType<ActivatedAbility>().Single();
        game.AddMana(game.Alice, "GG");

        (await game.ActivateAsync(game.Alice, ability, mine)).Should().BeTrue();
        await game.ResolveAsync();
        (await game.ActivateAsync(game.Alice, ability, theirs)).Should().BeTrue();
        await game.ResolveAsync();

        ooze.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        game.Alice.LifeTotal.Should().Be(22);
    }

    [Fact]
    public async Task HeritageReclamation_ItsDrawFromAnEmptyLibrary_LosesTheGame()
    {
        using var game = new TestGame(new TestSeat(Deck: []));
        var card = game.Place(game.Alice, "Heritage Reclamation", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        game.Script(game.Alice).QueueMode(2);
        game.Script(game.Alice).QueueTargets([]);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();
        game.CheckStateBasedActions();

        game.Alice.HasLost.Should().BeTrue("CR 704.5b: it tried to draw from an empty library");
    }

    [Fact]
    public async Task RelicOfProgenitus_AnEmptyGraveyardGivesNothingToExile()
    {
        using var game = new TestGame();
        var relic = (Permanent)game.Place(game.Alice, "Relic of Progenitus");
        var mine = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var tap = relic.Abilities.OfType<ActivatedAbility>().Single(a => a.TargetRequests.Count == 1);

        (await game.ActivateAsync(game.Alice, tap, game.Bob)).Should().BeTrue("a player is a legal target without a card");
        await game.ResolveAsync();

        mine.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.Zones.Exile.GetCards().Should().BeEmpty();
    }

    [Fact]
    public async Task RestInPeace_LeavesABounceAlone_AndStillAppliesOnALaterTurn()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Wastes", "Wastes"]), new TestSeat(Deck: ["Wastes", "Wastes"]));
        game.Place(game.Alice, "Rest in Peace");
        var bounced = game.Place(game.Bob, "Grizzly Bears");
        var dies = game.Place(game.Bob, "Hill Giant");
        var unsummon = game.Place(game.Alice, "Unsummon", ZoneType.Hand);
        game.AddMana(game.Alice, "U");
        (await game.CastAsync(game.Alice, unsummon, bounced)).Should().BeTrue();
        await game.ResolveAsync();
        bounced.Zone.Should().Be(ZoneType.Hand, "only a move to a graveyard is replaced (CR 614.6)");

        await game.RunTurnAsync(game.Alice);
        game.Leave(dies, ZoneType.Graveyard);

        dies.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task TerritorialKavu_CountsNoWastes_AndItsTriggerIsItsOwnAttackOnly()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Wastes"]), new TestSeat(Deck: ["Wastes"]));
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Wastes");
        var kavu = (Creature)game.Place(game.Alice, "Territorial Kavu");
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
        (kavu.GetEffectivePower(), kavu.GetEffectiveToughness()).Should().Be((1, 1), "Wastes has no basic land type");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(bears, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        game.Bob.LifeTotal.Should().Be(18);
        theirs.Zone.Should().Be(ZoneType.Graveyard);
        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty("another creature's attack is no trigger of the Kavu");
    }

    // CR 102.2, 810.3: a teammate is no opponent.
    [Fact]
    public async Task SoulGuideLantern_InATeamGame_SparesItsTeammatesGraveyard()
    {
        using var game = new TestGame(carol: new(), dave: new(),
            seatTeams: ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 1).Add(2, 0).Add(3, 1));
        var lantern = (Permanent)game.Place(game.Alice, "Soul-Guide Lantern");
        var cards = game.Players.Select(seat => game.Place(seat, "Grizzly Bears", ZoneType.Graveyard)).ToArray();
        var sweep = lantern.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.TargetRequests.Count == 0 && a.Costs.Count == 2 && a.Costs.All(c => c is not Majik.Core.Costs.ManaCostCost));

        (await game.ActivateAsync(game.Alice, sweep)).Should().BeTrue();
        await game.ResolveAsync();

        cards.Select(card => card.Zone).Should().Equal(
            ZoneType.Graveyard, ZoneType.Exile, ZoneType.Graveyard, ZoneType.Exile);
    }
}
