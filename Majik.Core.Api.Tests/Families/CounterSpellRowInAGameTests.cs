using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Rules;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Counter target [kind] spell." beside what else a card says, and what becomes of the countered spell
/// (CR 701.6a, 608.2b, 101.2).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class CounterSpellRowInAGameTests
{
    private static async Task ResolveTop(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
    }

    private static TestGame Seats(int seats)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray());
        return new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null);
    }

    // Bob casts on his own turn; Alice then has the card in hand with its mana.
    private static async Task<Spell> Theirs(TestGame game, string name, string mana, ZoneType from = ZoneType.Hand)
    {
        game.SetTurn(game.Bob);
        var card = game.Place(game.Bob, name, from);
        return await CannotBeCounteredGames.Cast(game, game.Bob, card, mana);
    }

    private static Card Ours(TestGame game, string name, string mana)
    {
        game.AddMana(game.Alice, mana);
        return (Card)game.Place(game.Alice, name, ZoneType.Hand);
    }

    private static List<Creature> Thopters(TestGame game) =>
        [.. game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Where(c => c is { IsToken: true })];

    private static List<SpellCounteredEvent> Countered(List<SpellCounteredEvent> events) =>
        [.. events.Where(e => e.Reason != SpellCounterReason.AllTargetsIllegal)];

    private static void IsOneThopter(TestGame game)
    {
        var thopter = Thopters(game).Should().ContainSingle().Subject;
        thopter.Subtypes.Should().Contain(CardSubtype.Thopter);
        thopter.HasType(CardType.Artifact).Should().BeTrue();
        thopter.HasEffectiveKeyword("Flying").Should().BeTrue();
        (thopter.GetEffectivePower(), thopter.GetEffectiveToughness()).Should().Be((1, 1));
    }

    // CR 115.1a and 601.2c: a creature spell is outside Muddle's printed target restriction.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ExpectsContainedFault]
    public async Task MuddleTheMixtureRejectsACreatureSpellAndCountersAnInstant(int seats)
    {
        using var game = Seats(seats);
        var creature = await Theirs(game, "Grizzly Bears", "1G");
        var muddle = Ours(game, "Muddle the Mixture", "UU");

        (await game.CastAsync(game.Alice, muddle, creature)).Should().BeFalse();
        await game.ResolveAsync();
        creature.Card.Zone.Should().Be(ZoneType.Battlefield);

        var instant = await Theirs(game, "Opt", "U");
        var countered = game.Record<SpellCounteredEvent>();
        (await game.CastAsync(game.Alice, muddle, instant)).Should().BeTrue();
        await game.ResolveAsync();
        Countered(countered).Should().ContainSingle().Which.CounteredSpell.Should().BeSameAs(instant);
    }

    // CR 107.4f, 202.3: the Phyrexian pip is paid with life or with mana, and counts one toward the mana value.
    [Theory]
    [InlineData("", 18)]
    [InlineData("U", 20)]
    public async Task MentalMisstep_CountersASpellOfManaValueOne_PayingLifeOrBlue(string mana, int life)
    {
        using var game = Seats(2);
        var events = game.Record<SpellCounteredEvent>();
        var elves = await Theirs(game, "Llanowar Elves", "G");
        var misstep = (Card)game.Place(game.Alice, "Mental Misstep", ZoneType.Hand);
        if (mana.Length > 0) game.AddMana(game.Alice, mana);

        (await game.CastAsync(game.Alice, misstep, elves)).Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(life);
        await game.ResolveAsync();

        elves.Card.Zone.Should().Be(ZoneType.Graveyard);
        Countered(events).Should().ContainSingle().Which.CounteredSpell.Should().BeSameAs(elves);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LaunchMishap_CountersTheCreatureSpell_AndMakesAThopter(int seats)
    {
        using var game = Seats(seats);
        var events = game.Record<SpellCounteredEvent>();
        var bears = await Theirs(game, "Grizzly Bears", "1G");
        var mishap = Ours(game, "Launch Mishap", "2UU");

        (await game.CastAsync(game.Alice, mishap, bears)).Should().BeTrue();
        await game.ResolveAsync();

        bears.Card.Zone.Should().Be(ZoneType.Graveyard);
        ((Card)bears.Card).Owner.Should().Be(game.Bob);
        Countered(events).Should().ContainSingle().Which.CounteredSpell.Should().BeSameAs(bears);
        IsOneThopter(game);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LaunchMishap_OnASpellThatCantBeCountered_StillMakesTheThopter(int seats)
    {
        using var game = Seats(seats);
        var tyrant = await Theirs(game, "Carnage Tyrant", "4GG");
        var mishap = Ours(game, "Launch Mishap", "2UU");

        (await game.CastAsync(game.Alice, mishap, tyrant)).Should().BeTrue("it is a legal target (CR 101.2)");
        await game.ResolveAsync();

        tyrant.Card.Zone.Should().Be(ZoneType.Battlefield);
        IsOneThopter(game);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LaunchMishap_WhoseSpellWasCounteredFirst_MakesNothing(int seats)
    {
        using var game = Seats(seats);
        var bears = await Theirs(game, "Grizzly Bears", "1G");
        var mishap = Ours(game, "Launch Mishap", "2UU");
        (await game.CastAsync(game.Alice, mishap, bears)).Should().BeTrue();
        await ScenarioKit.Cast(game, game.Alice, "Counterspell", "UU", bears);

        await game.ResolveAsync();

        mishap.Zone.Should().Be(ZoneType.Graveyard);
        Thopters(game).Should().BeEmpty("CR 608.2b: none of it happens");
    }

    [Theory]
    [InlineData("Shock", "R")]
    [InlineData("Opt", "U")]
    public async Task LaunchMishap_DoesNotTargetASpellOfAnotherKind(string name, string mana)
    {
        using var game = Seats(2);
        game.SetTurn(game.Bob);
        var card = game.Place(game.Bob, name, ZoneType.Hand);
        game.AddMana(game.Bob, mana);
        (await game.CastAsync(game.Bob, card, name == "Shock" ? [game.Alice] : [])).Should().BeTrue();
        var mishap = Ours(game, "Launch Mishap", "2UU");

        (await game.CastAsync(game.Alice, mishap)).Should().BeFalse("there is no creature or planeswalker spell (CR 601.2c)");

        mishap.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACounteredCopy_CeasesToExist_AndTheOriginalResolves(int seats)
    {
        using var game = Seats(seats);
        var bolt = await Theirs(game, "Opt", "U");
        var copier = game.Place(game.Alice, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(game.Alice, "RR");
        game.Script(game.Alice).QueueTargets([bolt]);
        (await game.CastAsync(game.Alice, copier)).Should().BeTrue();
        await ResolveTop(game);
        var copy = (Spell)game.Services.Stack.Top!;
        var counter = Ours(game, "Counterspell", "UU");

        (await game.CastAsync(game.Alice, counter, copy)).Should().BeTrue();
        var graveyard = game.Bob.Zones.Graveyard.Count;
        await ResolveTop(game);

        game.Services.Stack.GetAll().Should().Equal(bolt);
        game.Bob.Zones.Graveyard.Count.Should().Be(graveyard, "CR 707.10a: no card moves");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACounteredFlashbackSpell_IsExiled(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Bob);
        var card = game.Place(game.Bob, "Think Twice", ZoneType.Graveyard);
        game.AddMana(game.Bob, "2U");
        (await game.ActAsync(game.Bob, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new Majik.Core.Costs.FlashbackAlternativeCost(Majik.Core.ValueObjects.ManaCost.Parse("{2}{U}"))))).Should().BeTrue();
        var spell = game.Services.Stack.Top!;
        var counter = Ours(game, "Counterspell", "UU");

        (await game.CastAsync(game.Alice, counter, spell)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile, "CR 702.34a");
    }

    [Theory]
    [InlineData(true, ZoneType.Command)]
    [InlineData(false, ZoneType.Graveyard)]
    public async Task ACounteredCommander_GoesWhereItsOwnerChooses(bool command, ZoneType zone)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray(), Commanders: ["Azusa, Lost but Seeking"]);
        using var game = new TestGame(format: GameFormat.Commander, alice: seat, bob: seat);
        game.SetTurn(game.Bob);
        var commander = game.CommandersOf(game.Bob).Single();
        game.AddMana(game.Bob, "2G");
        var way = PlayPermissions.Casts(game.Bob, game.Players, game.Bob, 1).Single(cast => cast.Card == commander).Cost;
        (await game.ActAsync(game.Bob, new PriorityAction.CastSpell(commander, [], AlternativeCost: way))).Should().BeTrue();
        var counter = Ours(game, "Counterspell", "UU");
        (await game.CastAsync(game.Alice, counter, game.Services.Stack.Top!)).Should().BeTrue();
        game.Script(game.Bob).QueueYesNo(command);

        await game.ResolveAsync();
        game.CheckStateBasedActions();

        commander.Zone.Should().Be(zone, "CR 903.9a");
    }
}
