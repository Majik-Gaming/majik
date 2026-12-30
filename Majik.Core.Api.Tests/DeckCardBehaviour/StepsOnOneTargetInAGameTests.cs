using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>Cards whose later instruction is about an earlier target or an earlier number, at the cases their families'
/// games do not arrange: the target gone or changed hands, the announced X at its ends, and a copy.</summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("Each game is a case between two instructions of one card that no printed line shows alone.")]
public sealed class StepsOnOneTargetInAGameTests
{
    private const string Drana = "Drana, Kalastria Bloodchief";

    private static TestGame Seats(int seats, string[]? bobs = null)
    {
        var stocked = new TestSeat(Deck: ScenarioKit.Library);
        return new(stocked, bobs is null ? stocked : new TestSeat(Deck: bobs),
            seats > 2 ? stocked : null, dave: seats > 3 ? stocked : null);
    }

    private static ActivatedAbility PumpOf(Permanent source) => source.Abilities.OfType<ActivatedAbility>().Single();

    private static (int, int) Stats(Permanent card) => (card.GetEffectivePower(), card.GetEffectiveToughness());

    // CR 121.2, 119.3, 704.3: both instructions happen before anyone checks for a loss.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SignInBloodOnALibraryOfOneCardDrawsItAndLosesTheLife(int seats)
    {
        using var game = Seats(seats, ["Island"]);
        await ScenarioKit.Cast(game, game.Alice, "Sign in Blood", "BB", game.Bob);
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(18);
        game.Bob.TriedToDrawFromEmptyLibrary.Should().BeTrue();
        game.Bob.HasLost.Should().BeTrue("CR 704.5b: he drew from an empty library");
        game.Alice.LifeTotal.Should().Be(20);
    }

    // CR 611.2c, 608.2b: the target is judged as the spell resolves, and no instruction happens for one that changed hands.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SnakeskinVeilDoesNothingForACreatureTheCasterNoLongerControls(int seats)
    {
        using var game = Seats(seats);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, "Snakeskin Veil", "G", bear);
        game.Services.Effects.Register(ControlEffects.Gain(bear, game.Bob));
        await game.ResolveAsync();

        bear.Counters.Count(Counters.CounterType.PlusOnePlusOne).Should().Be(0);
        bear.HasEffectiveKeyword("Hexproof").Should().BeFalse();
    }

    // CR 122.1, 514.2: the counter stays; both keywords end with the turn.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TakeUpTheShieldsCounterStaysWhenItsKeywordsEnd(int seats)
    {
        using var game = Seats(seats);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, "Take Up the Shield", "1W", bear);
        await game.ResolveAsync();

        Stats(bear).Should().Be((3, 3));
        (bear.HasEffectiveKeyword("Lifelink"), bear.HasEffectiveKeyword("Indestructible")).Should().Be((true, true));
        game.Services.Effects.ExpireEndOfTurn();
        (bear.HasEffectiveKeyword("Lifelink"), bear.HasEffectiveKeyword("Indestructible")).Should().Be((false, false));
        Stats(bear).Should().Be((3, 3));
    }

    // CR 702.12b, 702.15b, 608.2b: both keywords do their work, and nothing happens once the target is gone.
    [Fact]
    public async Task TakeUpTheShieldsCreatureGainsLifeAndSurvivesLethalDamageAndMurder()
    {
        using var game = Seats(4);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        await ScenarioKit.Cast(game, game.Alice, "Take Up the Shield", "1W", bear);
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Alice, "Prey Upon", "G", bear, giant);
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Bob, "Murder", "1BB", bear);
        await game.ResolveAsync();

        (bear.Zone, giant.Zone, game.Alice.LifeTotal).Should().Be((ZoneType.Battlefield, ZoneType.Graveyard, 23));

        var other = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, "Take Up the Shield", "1W", other);
        ScenarioKit.Leave(game, other);
        await game.ResolveAsync();
        other.Counters.Count(Counters.CounterType.PlusOnePlusOne).Should().Be(0);
        Stats(bear).Should().Be((3, 3));
    }

    // CR 107.3a, 608.2c, 613.4c: one object may be both the target and the source.
    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 3)]
    [InlineData(4, 3)]
    public async Task DranaAimedAtItselfGrowsAndShrinksByTheSameX(int seats, int x)
    {
        using var game = Seats(seats);
        var drana = (Permanent)game.Place(game.Alice, Drana);
        game.AddMana(game.Alice, x == 0 ? "BB" : $"{x}BB");
        game.Script(game.Alice).QueueX(x);
        (await game.ActivateAsync(game.Alice, PumpOf(drana), drana)).Should().BeTrue();
        await game.ResolveAsync();

        Stats(drana).Should().Be((4 + x, 4 - x));
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Fact]
    public async Task DranaCannotAnnounceAnXTheManaDoesNotPay()
    {
        using var game = Seats(2);
        var drana = (Permanent)game.Place(game.Alice, Drana);
        game.AddMana(game.Alice, "1BB");
        game.Script(game.Alice).QueueX(3);
        (await game.ActivateAsync(game.Alice, PumpOf(drana), drana)).Should().BeFalse();

        Stats(drana).Should().Be((4, 4));
    }

    // CR 113.7a, 400.7: the ability resolves without its source; only the part about the source is lost.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DranaGoneBeforeTheResolutionStillShrinksTheTarget(int seats)
    {
        using var game = Seats(seats);
        var drana = (Permanent)game.Place(game.Alice, Drana);
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.AddMana(game.Alice, "2BB");
        game.Script(game.Alice).QueueX(2);
        (await game.ActivateAsync(game.Alice, PumpOf(drana), giant)).Should().BeTrue();
        ScenarioKit.Leave(game, drana);
        await game.ResolveAsync();

        Stats(giant).Should().Be((3, 1));
        drana.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 119.4, 107.3a: X is bounded by the life that can be paid, and is no part of the mana.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ToxicDelugeTakesAnyXUpToTheCastersLifeAndKeepsItsGroup(int seats)
    {
        using var game = new TestGame(new(Life: 5, Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library),
            seats > 2 ? new(Deck: ScenarioKit.Library) : null, dave: seats > 3 ? new(Deck: ScenarioKit.Library) : null);
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        var deluge = game.Place(game.Alice, "Toxic Deluge", ZoneType.Hand);
        game.AddMana(game.Alice, "2B");
        game.Script(game.Alice).QueueX(6);
        (await game.CastAsync(game.Alice, deluge)).Should().BeFalse("CR 119.4: more life than the caster has can't be paid");
        (game.Alice.LifeTotal, deluge.Zone).Should().Be((5, ZoneType.Hand));

        game.Script(game.Alice).QueueX(4);
        (await game.CastAsync(game.Alice, deluge)).Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(1, "CR 601.2h: the life is paid with the cast");
        await game.ResolveAsync();
        giant.Zone.Should().Be(ZoneType.Graveyard);

        var late = (Permanent)await game.EnterAsync(game.Bob, "Grizzly Bears");
        Stats(late).Should().Be((2, 2), "CR 611.2c: the group was fixed as the spell resolved");
    }

    // CR 707.10: a copy keeps the X and pays nothing.
    [Fact]
    public async Task ACopyOfToxicDelugeHasTheSameXAndPaysNoLife()
    {
        using var game = Seats(2);
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        var deluge = game.Place(game.Alice, "Toxic Deluge", ZoneType.Hand);
        game.AddMana(game.Alice, "2B");
        game.Script(game.Alice).QueueX(2);
        (await game.CastAsync(game.Alice, deluge)).Should().BeTrue();
        await ScenarioKit.CopyAndResolve(game, game.Bob, []);

        giant.Zone.Should().Be(ZoneType.Graveyard, "-2/-2 twice");
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((18, 20));
    }

    // CR 608.2b: with its one target gone the spell does nothing, so no token is made.
    [Theory]
    [InlineData("Cunning Maneuver", "1R", 5, 3)]
    [InlineData("Jace's Scrutiny", "1U", -2, 2)]
    [InlineData("Sokka's Sword Training", "1W", 4, 4)]
    public async Task APumpThenATokenDoesBothOrNeither(string name, string mana, int power, int toughness)
    {
        using var game = Seats(4);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, name, mana, bear);
        await game.ResolveAsync();
        Stats(bear).Should().Be((power, toughness));
        Clues(game).Should().Be(1);

        var other = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, name, mana, other);
        ScenarioKit.Leave(game, other);
        await game.ResolveAsync();
        Clues(game).Should().Be(1);
    }

    // CR 107.3a: X may be zero, and the part without a number still happens.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KessigWolfRunForAnXOfZeroStillGivesTrample(int seats)
    {
        using var game = Seats(seats);
        var run = (Permanent)game.Place(game.Alice, "Kessig Wolf Run");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "RG");
        game.Script(game.Alice).QueueX(0);
        var pump = run.Abilities.OfType<ActivatedAbility>().Single(ability => ability is not IManaAbility);
        (await game.ActivateAsync(game.Alice, pump, bear)).Should().BeTrue();
        await game.ResolveAsync();

        Stats(bear).Should().Be((2, 2));
        CombatAbilities.HasKeyword(bear, "Trample").Should().BeTrue();
    }

    // CR 608.2n: the spell itself is no card in the graveyard while it resolves.
    [Fact]
    public async Task ViolentUrgeDoesNotCountItselfAmongTheFourCardTypes()
    {
        using var game = Seats(2);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        foreach (var name in new[] { "Forest", "Grizzly Bears", "Sol Ring" }) game.Place(game.Alice, name, ZoneType.Graveyard);
        await ScenarioKit.Cast(game, game.Alice, "Violent Urge", "R", bear);
        await game.ResolveAsync();

        CombatAbilities.HasKeyword(bear, "First strike").Should().BeTrue();
        CombatAbilities.HasKeyword(bear, "Double strike").Should().BeFalse();
    }

    // CR 707.10c, 109.5: "that creature" of a copy is the copy's own target, and "your graveyard" its controller's.
    [Fact]
    public async Task ACopyOfViolentUrgeIsAboutItsOwnTargetAndItsOwnControllersGraveyard()
    {
        using var game = Seats(2);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        foreach (var name in new[] { "Forest", "Grizzly Bears", "Sol Ring", "Lightning Bolt" })
            game.Place(game.Bob, name, ZoneType.Graveyard);
        await ScenarioKit.Cast(game, game.Alice, "Violent Urge", "R", bear);
        await ScenarioKit.CopyAndResolve(game, game.Bob, [giant]);

        (Stats(giant), Stats(bear)).Should().Be(((4, 3), (3, 2)));
        CombatAbilities.HasKeyword(giant, "Double strike").Should().BeTrue();
        CombatAbilities.HasKeyword(bear, "Double strike").Should().BeFalse();
    }

    // CR 608.2b: no instruction happens, the one about no target included.
    [Fact]
    public async Task TamiyosSafekeepingGainsNoLifeForAPermanentThatChangedHands()
    {
        using var game = Seats(2);
        var ring = (Permanent)game.Place(game.Alice, "Sol Ring");
        await ScenarioKit.Cast(game, game.Alice, "Tamiyo's Safekeeping", "G", ring);
        game.Services.Effects.Register(ControlEffects.Gain(ring, game.Bob));
        await game.ResolveAsync();

        ring.HasEffectiveKeyword("Hexproof").Should().BeFalse();
        ring.HasEffectiveKeyword("Indestructible").Should().BeFalse();
        game.Alice.LifeTotal.Should().Be(20);
    }

    private static int Clues(TestGame game) => game.Alice.Zones.Battlefield.GetCards().Count(card => card.HasSubtype(CardSubtype.Clue));
}
