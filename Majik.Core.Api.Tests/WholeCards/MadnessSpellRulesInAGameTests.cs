using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class MadnessSpellRulesInAGameTests
{
    [Fact]
    public async Task BitingRainCanResolveOnAnEmptyBattlefield()
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var rain = game.Place(game.Alice, "Biting Rain", ZoneType.Hand);
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        game.AddMana(game.Alice, "2BB");

        Assert.True(await game.CastAsync(game.Alice, rain));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, rain.Zone);
        Assert.All(game.Players, player => Assert.Empty(player.Zones.Battlefield.CardsView));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BrokenConcentrationCountersEitherKindOfSpell(int seats, bool creature)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var other = game.Players[^1];
        var target = game.Place(other, creature ? "Grizzly Bears" : "Lightning Bolt", ZoneType.Hand);
        game.SetTurn(other, StepStateType.PreCombatMain);
        game.AddMana(other, creature ? "1G" : "R");
        Assert.True(await game.CastAsync(other, target, creature ? [] : [game.Alice]));
        var counter = game.Place(game.Alice, "Broken Concentration", ZoneType.Hand);
        game.AddMana(game.Alice, "1UU");

        Assert.True(await game.CastAsync(game.Alice, counter, game.Services.Stack.Top!));
        await game.ResolveAsync();

        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, counter.Zone);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
    }

    // CR 105.2, 601.2c — colorless qualifies, while a multicolor card with black among its colors does not.
    [Theory]
    [InlineData("Goblin Guide")]
    [InlineData("Ornithopter")]
    public async Task DarkWitheringOffersOnlyNonblackCreatures(string name)
    {
        using var game = new TestGame();
        var dark = game.Place(game.Alice, "Dark Withering", ZoneType.Hand);
        var legal = game.Place(game.Bob, name);
        var black = game.Place(game.Bob, "Putrid Imp");
        var redAndBlackCreature = game.Place(game.Bob, "Mayhem Devil");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "4BB");
        var log = new DecisionLog();
        log.Attach(game.Game);

        Assert.True(await game.CastAsync(game.Alice, dark, legal));
        var offered = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseTargets>()).Request.LegalCandidates;
        Assert.Contains(legal, offered);
        Assert.DoesNotContain(black, offered);
        Assert.DoesNotContain(redAndBlackCreature, offered);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, legal.Zone);
        Assert.Equal(ZoneType.Battlefield, black.Zone);
        Assert.Equal(ZoneType.Battlefield, redAndBlackCreature.Zone);
    }

    [Fact]
    public async Task DarkWitheringLeavesItsDepartedTargetInExile()
    {
        using var game = new TestGame();
        var dark = game.Place(game.Alice, "Dark Withering", ZoneType.Hand);
        var target = game.Place(game.Bob, "Goblin Guide");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "4BB");

        Assert.True(await game.CastAsync(game.Alice, dark, target));
        game.Leave(target, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, target.Zone);
        Assert.Equal(ZoneType.Graveyard, dark.Zone);
    }

    // CR 502.3, 601.2c — the spell holds the creatures chosen, including one that was already tapped.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ChillingGraspHoldsExactlyTheChosenCreatures(int count)
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var other = game.Players[^1];
        var first = (Permanent)game.Place(other, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Bob, "Wind Drake");
        var stone = game.Place(other, "Mind Stone");
        first.Tap();
        var grasp = game.Place(game.Alice, "Chilling Grasp", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2U");
        game.Script(game.Alice).QueueTargets(new[] { first, second }.Take(count).Cast<object>().ToArray());
        var log = new DecisionLog();
        log.Attach(game.Game);

        Assert.True(await game.CastAsync(game.Alice, grasp));
        var offered = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseTargets>()).Request.LegalCandidates;
        Assert.DoesNotContain(stone, offered);
        await game.ResolveAsync();

        Assert.True(first.IsTapped);
        Assert.Equal(count == 2, second.IsTapped);
        Assert.Equal(count >= 1, UntapStepRestrictions.ShouldSkipUntap(first, other));
        Assert.Equal(count == 2, UntapStepRestrictions.ShouldSkipUntap(second, game.Bob));
    }
}
