using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The corners of an amount counted as a spell or ability resolves (CR 608.2h), on the cards that print one: the source
/// gone or back as another object (CR 400.7), what a player controls against what they own (CR 109.5), a type that
/// changed (CR 613.1d), the spell itself, and one life gain or several draws (CR 119.9, 121.2).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class CountedAmountCornersInAGameTests
{
    private const string Bears = "Grizzly Bears";

    private static TestGame NewGame(int seats = 2) =>
        new(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library),
            seats > 2 ? new TestSeat(Deck: ScenarioKit.Library) : null,
            dave: seats > 3 ? new TestSeat(Deck: ScenarioKit.Library) : null, playersGame: true);

    [Theory]
    [InlineData("Goldnight Redeemer", 4)] // two others, whether or not the source is there
    [InlineData("Dwarven Priest", 2)]     // the source would have been the third
    public async Task TheSourceHasLeft_TheRestAreCounted(string name, int gained)
    {
        using var game = NewGame();
        game.SetTurn(game.Alice);
        for (var i = 0; i < 2; i++) game.Place(game.Alice, Bears);
        var life = game.Alice.LifeTotal;
        var source = await game.EnterAsync(game.Alice, name);
        game.CheckStateBasedActions();
        await ScenarioKit.Cast(game, game.Bob, "Murder", "{1}{B}{B}", source);
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Graveyard);
        (game.Alice.LifeTotal - life).Should().Be(gained);
    }

    /// <summary>CR 400.7: the first ability counts the returned Angel as another creature, the second does not.</summary>
    [Fact]
    public async Task ASourceThatCameBack_IsAnotherCreatureToItsFirstAbility()
    {
        using var game = NewGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Bears);
        var life = game.Alice.LifeTotal;
        var source = await game.EnterAsync(game.Alice, "Goldnight Redeemer");
        game.CheckStateBasedActions();
        await ScenarioKit.Cast(game, game.Alice, "Cloudshift", "{W}", source);
        await game.ResolveAsync();

        (game.Alice.LifeTotal - life).Should().Be(2 + 4);
    }

    [Fact]
    public async Task TokensMadeInResponse_AreCounted()
    {
        using var game = NewGame();
        game.SetTurn(game.Alice);
        var life = game.Alice.LifeTotal;
        await ScenarioKit.Cast(game, game.Alice, "Folk Medicine", "{2}{G}");
        await ScenarioKit.Cast(game, game.Alice, "Raise the Alarm", "{1}{W}");
        await game.ResolveAsync();

        (game.Alice.LifeTotal - life).Should().Be(2);
    }

    /// <summary>CR 109.5: each Honden asks its controller's Shrines, its own among them, on that player's upkeep only.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenHonden_CountsItsControllersShrines(int seats)
    {
        using var game = NewGame(seats);
        ScenarioKit.Steal(game, game.Bob, game.Alice, "Honden of Cleansing Fire");
        game.Place(game.Alice, "Honden of Seeing Winds");
        game.Place(game.Bob, "Honden of Cleansing Fire");
        var life = game.Players.Select(p => p.LifeTotal).ToList();
        var hands = game.Players.Select(p => p.Zones.Hand.Count).ToList();
        var gains = game.Record<LifeChangedEvent>();
        game.SetTurn(game.Alice);

        await game.BeginStepAsync(StepStateType.Upkeep);
        await game.ResolveAsync();

        game.Players.Select((p, i) => p.LifeTotal - life[i]).Should().Equal(Enumerable.Range(0, seats).Select(i => i == 0 ? 4 : 0));
        game.Players.Select((p, i) => p.Zones.Hand.Count - hands[i]).Should().Equal(Enumerable.Range(0, seats).Select(i => i == 0 ? 2 : 0));
        gains.Should().ContainSingle("CR 119.9: one gain, whatever was counted");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Glimmerpost_CountsEverySeatsLoci_AndNoneItIsNot(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        foreach (var seat in game.Players) game.Place(seat, "Glimmerpost");
        var life = game.Alice.LifeTotal;
        await game.EnterAsync(game.Alice, "Glimmerpost");
        await game.ResolveAsync();
        (game.Alice.LifeTotal - life).Should().Be(seats + 1);

        // CR 305.7: a nonbasic land that is a Mountain has lost its other land types and its abilities.
        game.Place(game.Bob, "Blood Moon");
        await game.EnterAsync(game.Alice, "Glimmerpost");
        await game.ResolveAsync();
        (game.Alice.LifeTotal - life).Should().Be(seats + 1);
    }

    /// <summary>CR 613.1d, 702.73a: the type is what the permanent is now, and Elf counts at every seat.</summary>
    [Fact]
    public async Task ATypeThatChanged_IsReadAsItIs()
    {
        using var game = NewGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Forest");
        game.Place(game.Bob, "Stomping Ground");
        game.Place(game.Bob, "Blood Moon");
        var life = game.Alice.LifeTotal;
        await ScenarioKit.Cast(game, game.Alice, "Fruition", "{G}");
        await game.ResolveAsync();
        (game.Alice.LifeTotal - life).Should().Be(1, "the other is a Mountain");

        game.Place(game.Bob, "Changeling Outcast");
        var source = (Permanent)game.Place(game.Alice, "Wellwisher");
        source.ClearSummoningSickness();
        life = game.Alice.LifeTotal;
        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<Abilities.IActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();
        (game.Alice.LifeTotal - life).Should().Be(2);
    }

    /// <summary>CR 608.2n, 702.34a: a spell is on the stack as it counts, from the hand and from the graveyard.</summary>
    [Fact]
    public async Task ASpellDoesNotCountItself()
    {
        using var game = NewGame();
        game.SetTurn(game.Alice);
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Island", ZoneType.Graveyard);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island", ZoneType.Hand);
        game.Place(game.Bob, "Island", ZoneType.Graveyard);
        var life = game.Alice.LifeTotal;
        await ScenarioKit.Cast(game, game.Alice, "Ancestral Tribute", "{5}{W}{W}");
        await game.ResolveAsync();
        (game.Alice.LifeTotal - life).Should().Be(4);

        life = game.Alice.LifeTotal;
        await ScenarioKit.Cast(game, game.Alice, "Gerrard's Wisdom", "{2}{W}{W}");
        await game.ResolveAsync();
        (game.Alice.LifeTotal - life).Should().Be(6);
    }

    /// <summary>CR 119.9, 614.1: one gain of the whole number, so what watches a gain sees one and a doubling applies once.</summary>
    [Fact]
    public async Task TheLifeIsOneGain()
    {
        using var game = NewGame();
        game.SetTurn(game.Alice);
        var mate = (Permanent)game.Place(game.Alice, "Ajani's Pridemate");
        game.Place(game.Alice, Bears);
        game.Place(game.Alice, "Boon Reflection");
        var life = game.Alice.LifeTotal;
        await ScenarioKit.Cast(game, game.Alice, "Festival of Trokin", "{W}");
        await game.ResolveAsync();

        (game.Alice.LifeTotal - life).Should().Be(8);
        mate.Counters.Count(Counters.CounterType.PlusOnePlusOne).Should().Be(1);
    }

    /// <summary>CR 121.2, 614.11: the cards are drawn one at a time, and a replacement of one leaves the others.</summary>
    [Fact]
    public async Task EachDrawIsItsOwn_AndTheNumberIsCountedOnce()
    {
        using var game = NewGame();
        game.SetTurn(game.Alice);
        for (var i = 0; i < 2; i++) game.Place(game.Alice, Bears);
        var draws = game.Record<CardDrawnEvent>();
        var replaced = 0;
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) => intent.Player == game.Alice && replaced == 0,
            (_, _) =>
            {
                replaced++;
                game.Place(game.Alice, Bears);
                return null;
            }));
        await game.EnterAsync(game.Alice, "Regal Force");
        await game.ResolveAsync();

        replaced.Should().Be(1);
        draws.Should().HaveCount(2, "three green creatures were counted, one draw was replaced, and the fourth came later");
    }

    /// <summary>CR 704.5f, 113.7a: with an empty hand Tishana dies first, and the ability counts the creatures that are left.</summary>
    [Fact]
    public async Task Tishana_WithAnEmptyHand_CountsTheCreaturesLeft()
    {
        using var game = NewGame();
        game.SetTurn(game.Alice);
        for (var i = 0; i < 2; i++) game.Place(game.Alice, Bears);
        game.Place(game.Bob, Bears);
        var spell = game.Place(game.Alice, "Tishana, Voice of Thunder", ZoneType.Hand);
        game.AddMana(game.Alice, "{5}{G}{U}");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Hand.Count.Should().Be(2);
    }

    /// <summary>CR 503.1a, 513.1a: the Journal at the upkeep and the Lore at the end step count the hand as it is then.</summary>
    [Fact]
    public async Task TheHandIsCountedAtEachStep()
    {
        using var game = NewGame();
        game.Place(game.Alice, "Venser's Journal");
        game.Place(game.Alice, "Demonic Lore");
        for (var i = 0; i < 9; i++) game.Place(game.Alice, "Island", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(game.Bob, "Island", ZoneType.Hand);
        var (mine, theirs) = (game.Alice.LifeTotal, game.Bob.LifeTotal);

        await game.RunTurnAsync(game.Alice);

        game.Alice.Zones.Hand.Count.Should().Be(10, "nine, the draw step, and no maximum hand size (CR 402.2)");
        (game.Alice.LifeTotal - mine).Should().Be(9 - 20);
        game.Bob.LifeTotal.Should().Be(theirs);
    }
}
