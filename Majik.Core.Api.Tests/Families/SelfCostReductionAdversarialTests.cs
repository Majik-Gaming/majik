using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Players.Agents;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A spell's own reduction against the other things that change its cost, on claimed cards in real games
/// (CR 601.2f, 601.2h, 613, 903.8). Frogmite costs {4}, Thoughtcast {4}{U}; each takes {1} off for each artifact.</summary>
public sealed class SelfCostReductionAdversarialTests
{
    private static List<Permanent> Artifacts(TestGame game, int count)
    {
        var placed = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(game.Alice, "Darksteel Relic")).ToList();
        foreach (var relic in placed) relic.Tap();
        return placed;
    }

    private static async Task<bool> Try(TestGame game, Card spell, string funds)
    {
        game.AddMana(game.Alice, funds);
        var cast = await game.CastAsync(game.Alice, spell);
        using var scope = game.Game.EnterScope();
        game.Alice.EmptyManaPool();
        return cast;
    }

    /// <summary>The cast of a card in the graveyard as the offer lists it, taken when the offer has it.</summary>
    private static async Task<bool> Flashback(TestGame game, Card spell, string funds)
    {
        game.AddMana(game.Alice, funds);
        var context = game.Context(game.Alice);
        var offered = PriorityLegalActions.Build(context).CastOptions!.Where(o => o.CardInstanceId == spell.InstanceId)
            .Select(o => o.Id).ToHashSet();
        var way = CastOptions.Candidates(game.Alice, context).SingleOrDefault(o => offered.Contains(o.Id) && o.Card == spell);
        var cast = way is not null && await game.ActAsync(game.Alice,
            new PriorityAction.CastSpell(spell, [], AlternativeCost: way.Alternative, AdditionalCosts: way.Additional));
        using var scope = game.Game.EnterScope();
        game.Alice.EmptyManaPool();
        return cast;
    }

    private static Card InHand(TestGame game, string name) => (Card)game.Place(game.Alice, name, ZoneType.Hand);

    [Fact]
    public async Task AnIncreaseIsAddedBeforeTheReductionIsTakenOff()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Artifacts(game, 6);
        game.Place(game.Bob, "Thalia, Guardian of Thraben");
        var spell = InHand(game, "Thoughtcast");

        // {4}{U} + {1} - {6} leaves {U}: the increase is inside the generic part the reduction takes off.
        (await Try(game, spell, "{1}")).Should().BeFalse("the blue symbol is never lowered");
        (await Try(game, spell, "{U}")).Should().BeTrue();
    }

    [Fact]
    public async Task AMinimumAppliesAfterTheReduction()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Artifacts(game, 6);
        game.Place(game.Bob, "Trinisphere");
        var spell = InHand(game, "Frogmite");

        (await Try(game, spell, "{2}")).Should().BeFalse("Trinisphere asks three");
        (await Try(game, spell, "{3}")).Should().BeTrue();
    }

    [Fact]
    public async Task APermanentThatBecameOfTheCountedTypeIsCounted()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var vault = (Permanent)game.Place(game.Alice, "Mutavault");
        vault.Tap();
        var spell = InHand(game, "Argivian Phalanx");
        (await Try(game, spell, "{4}{W}")).Should().BeFalse("a land is no creature");

        game.AddMana(game.Alice, "{1}");
        (await game.ActivateAsync(game.Alice, vault.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility))).Should().BeTrue();
        await game.ResolveAsync();

        // {5}{W} less the one creature the Mutavault now is (CR 613, 702.41a).
        (await Try(game, spell, "{3}{W}")).Should().BeFalse();
        (await Try(game, spell, "{4}{W}")).Should().BeTrue();
    }

    [Fact]
    public async Task TheCommanderTaxIsPartOfWhatIsLowered()
    {
        using var game = new TestGame(new TestSeat(Commanders: ["Leonardo, Worldly Warrior"]), new TestSeat(Commanders: ["Isamaru, Hound of Konda"]), format: GameFormat.Commander);
        game.SetTurn(game.Alice);
        var commander = game.CommandersOf(game.Alice).Single();
        var bears = Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToList();

        // {7}{W} less two creatures.
        (await Try(game, commander, "{4}{W}")).Should().BeFalse();
        (await Try(game, commander, "{5}{W}")).Should().BeTrue();
        await game.ResolveAsync();
        // CR 903.9a: it dies, and its owner puts it back into the command zone.
        game.Script(game.Alice).QueueYesNo(true);
        game.Leave(commander, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        commander.Zone.Should().Be(ZoneType.Command);

        // The second cast owes {2} more, and the reduction comes off the whole (CR 903.8, 118.9d).
        (await Try(game, commander, "{6}{W}")).Should().BeFalse();
        (await Try(game, commander, "{7}{W}")).Should().BeTrue();
        bears.Should().HaveCount(2);
    }

    [Fact]
    public async Task AFlashbackCostIsLoweredToo()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Artifacts(game, 3);
        var spell = (Card)game.Place(game.Alice, "Thoughtcast", ZoneType.Graveyard);
        var mage = InHand(game, "Snapcaster Mage");
        game.AddMana(game.Alice, "{1}{U}");
        game.Script(game.Alice).QueueTargets([spell]);
        (await game.CastAsync(game.Alice, mage)).Should().BeTrue();
        await game.ResolveAsync();

        (await Flashback(game, spell, "{U}")).Should().BeFalse("flashback costs {4}{U}, less three");
        (await Flashback(game, spell, "{1}{U}")).Should().BeTrue();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task TheSameReductionIsNeverTakenTwice(int artifacts)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Artifacts(game, artifacts);
        var spell = InHand(game, "Sojourner's Companion");

        // {7} less the count once: a second Affinity from the text binder would make it cheaper (CR 702.41b).
        (await Try(game, spell, $"{{{7 - artifacts - 1}}}")).Should().BeFalse();
        (await Try(game, spell, $"{{{7 - artifacts}}}")).Should().BeTrue();
    }
}
