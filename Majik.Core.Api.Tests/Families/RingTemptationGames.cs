using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class RingTemptationGames
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EntryTemptsItsControllerAndRequiresChoosingTheirCreature(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var other = game.Place(you, "Grizzly Bears");
        var chosen = game.Place(you, "Slippery Bogle");
        var opponent = game.Place(game.Bob, "Grizzly Bears");
        var builder = CardDefinition.Creature("Fixture Enraged Huorn", "", 4, 5);
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(
            "When this creature enters, the Ring tempts you.", EmbeddedCardRepository.Shared.GetByName("Enraged Huorn"), out _);
        if (frame is not null) builder.WithAbility(frame);
        var entrant = (Permanent)DefinitionBuild.Build(builder.Build(), you);
        game.Script(you).QueueFromBattlefield(options =>
        {
            Assert.Equal(3, options.Count);
            Assert.Contains(entrant, options);
            Assert.Contains(other, options);
            Assert.Contains(chosen, options);
            Assert.DoesNotContain(opponent, options);
            Assert.Equal(1, you.Ring?.TemptCount);
            return chosen;
        });

        // CR 701.54a–d and the set ruling: the emblem advances before the mandatory,
        // non-targeted choice. Hexproof does not exclude the chosen creature.
        await game.EnterAsync(you, entrant);
        await game.ResolveAsync();

        Assert.Equal(1, you.Ring?.TemptCount);
        Assert.Same(chosen, you.Ring?.RingBearer);
        Assert.Null(game.Bob.Ring);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CallAndGandalfWatchDifferentPartsOfTheChoice(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, "Call of the Ring");
        var gandalf = (Permanent)game.Place(you, "Gandalf, Friend of the Shire");
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        foreach (var _ in Enumerable.Range(0, 4)) game.Place(you, "Island", ZoneType.Library);

        var completed = game.Record<RingTemptedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.Script(you).QueueFromBattlefield(cards => gandalf);
        game.Script(you).QueueYesNo(false);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Empty(draws);
        Assert.Equal(20, you.LifeTotal);
        Assert.Same(gandalf, you.Ring?.RingBearer);
        var ring = you.Ring;

        game.Script(you).QueueFromBattlefield(cards => gandalf);
        game.Script(you).QueueYesNo(true);
        await Tempt(game, you);
        await game.ResolveAsync();
        Assert.Single(draws);
        Assert.Equal(18, you.LifeTotal);
        Assert.Equal(gandalf.Ref, completed[1].Previous);
        Assert.Equal(gandalf.Ref, completed[1].ChosenObject);

        game.Script(you).QueueFromBattlefield(cards => bear);
        game.Script(you).QueueYesNo(true);
        await Tempt(game, you);
        // The trigger belongs to its original controller. Its condition still
        // names the chosen object after the designation and source have gone.
        game.Leave(bear, ZoneType.Exile);
        game.Leave(gandalf, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(3, draws.Count);
        Assert.Equal(16, you.LifeTotal);

        await Tempt(game, you);
        await game.ResolveAsync();
        Assert.Same(ring, you.Ring);
        Assert.Null(you.Ring?.RingBearer);
        Assert.Equal(Enumerable.Range(1, 4), completed.Select(item => item.Count));
        Assert.Equal(3, completed.Count(item => item.ChosenObject is not null));
        Assert.Equal(3, draws.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RangersRecheckTheDesignationWhenLandfallResolves(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var rangers = (Permanent)game.Place(you, "Dúnedain Rangers");
        game.Enter(game.Bob, "Forest");
        await game.ResolveAsync();
        Assert.Null(you.Ring);

        game.Enter(you, "Forest");
        await Tempt(game, you);
        Assert.Same(rangers, you.Ring?.RingBearer);
        await game.ResolveAsync();
        Assert.Equal(1, you.Ring?.TemptCount);

        rangers.ChangeController(game.Bob);
        rangers.ChangeController(you);
        Assert.Null(you.Ring?.RingBearer);
        game.Enter(you, "Forest");
        await game.ResolveAsync();
        Assert.Same(rangers, you.Ring?.RingBearer);
        game.Enter(you, "Forest");
        await game.ResolveAsync();
        Assert.Equal(2, you.Ring?.TemptCount);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FourthStageStillHitsEveryOpponentAfterFiveTemptations(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var bearer = (Permanent)game.Place(you, "Grizzly Bears");
        game.Place(you, "Forest", ZoneType.Library);
        var loot = game.Place(you, "Island", ZoneType.Library);
        for (var i = 0; i < 5; ++i) await Tempt(game, you);

        var draws = game.Record<CardDrawnEvent>();
        game.Script(you).QueueFromHand(cards =>
        {
            Assert.Contains(loot, cards);
            return loot;
        });
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(bearer, game.Bob)]));
        await game.RunTurnAsync(you);

        Assert.Equal(5, you.Ring?.TemptCount);
        Assert.Contains(draws, draw => draw.Card == loot);
        Assert.Equal(ZoneType.Graveyard, loot.Zone);
        foreach (var opponent in game.Players.Skip(1))
            Assert.Equal(opponent == game.Bob ? 15 : 17, opponent.LifeTotal);
        Assert.Equal(20, you.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnIllegalTargetStopsTemptationButZeroOptionalTargetsDoNot(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var target = game.Place(game.Bob, "Grizzly Bears");
        await ScenarioKit.Cast(game, you, "Claim the Precious", "2B", target);
        game.Leave(target, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Null(you.Ring);

        game.AddMana(you, "3UU");
        var horses = game.Place(you, "Horses of the Bruinen", ZoneType.Hand);
        game.Script(you).QueueTargets([]);
        Assert.True(await game.CastAsync(you, horses));
        await game.ResolveAsync();
        Assert.Equal(1, you.Ring?.TemptCount);
        Assert.Null(you.Ring?.RingBearer);
    }

    internal static async ValueTask Tempt(TestGame game, Player you)
    {
        using var scope = game.Game.EnterScope();
        await TemptAction.RunAsync(you, ResolutionContext.For(you, null, null, null, default));
    }
}
