using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class MayPayEdgesTests
{
    private static TestGame Game() => new(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));

    // CR 603.6a-b, 603.10, 611.3c: use power on entry, including continuous effects.
    // There is no intervening "if" to test it again as the ability resolves (CR 603.4).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MentorChecksPowerAsTheCreatureEnters(bool anthem)
    {
        using var game = Game();
        game.SetTurn(game.Alice);
        game.Enter(game.Alice, "Mentor of the Meek");
        game.Enter(game.Bob, "Grizzly Bears");
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        var land = (Permanent)game.Place(game.Alice, "Plains");
        if (anthem) game.Place(game.Alice, "Glorious Anthem");
        game.Enter(game.Alice, "Grizzly Bears");
        Assert.Equal(anthem ? 0 : 1, game.Services.Triggers.PendingCount);
        if (!anthem)
        {
            game.Enter(game.Alice, "Glorious Anthem");
            game.Script(game.Alice).QueueYesNo(true);
        }
        var before = game.Alice.Zones.Hand.Count;
        await game.ResolveAsync();
        Assert.Equal(!anthem, land.IsTapped);
        Assert.Equal(before + (anthem ? 0 : 1), game.Alice.Zones.Hand.Count);
    }

    // CR 109.5, 603.3a: neither the owner nor the later controller is asked to pay.
    [Fact]
    public async Task TheControllerAtTheDrawPaysAndDraws()
    {
        using var game = Game();
        game.SetTurn(game.Alice);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var eye = (Permanent)game.Place(game.Alice, "Mind's Eye");
        var mine = (Permanent)game.Place(game.Alice, "Wastes");
        var theirs = (Permanent)game.Place(game.Bob, "Wastes");
        using (game.Game.EnterScope())
        {
            eye.ChangeController(game.Bob);
            Fx.DrawCardsForTests(game.Alice, 1);
            eye.ChangeController(game.Alice);
        }
        game.Script(game.Bob).QueueYesNo(true);
        // Bob draws as he pays. Alice now controls the Eye and may pay for this second draw.
        game.Script(game.Alice).QueueYesNo(false);
        var before = game.Bob.Zones.Hand.Count;
        await game.ResolveAsync();
        Assert.Equal([game.Bob, game.Alice], log.Entries.Select(e => e.Decision).OfType<YesNo>().Select(q => q.For));
        Assert.True(theirs.IsTapped);
        Assert.False(mine.IsTapped);
        Assert.Equal(before + 1, game.Bob.Zones.Hand.Count);
    }

    // CR 118.12, 400.7: the first part can fail without undoing payment or suppressing the token.
    [Fact]
    public async Task KrakenReturnsAsANewObjectAndStillMakesTheTentacle()
    {
        using var game = Game();
        game.SetTurn(game.Alice);
        var kraken = (Permanent)game.Place(game.Alice, "Nadir Kraken");
        var land = (Permanent)game.Place(game.Alice, "Island");
        using (game.Game.EnterScope()) Fx.DrawCardsForTests(game.Alice, 1);
        game.Leave(kraken, ZoneType.Exile);
        game.MoveOntoBattlefield(game.Alice, kraken);
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.True(land.IsTapped);
        Assert.Equal(0, kraken.Counters.Count(Counters.CounterType.PlusOnePlusOne));
        Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Creature>(), c => c.IsToken && c.Name.Contains("Tentacle"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingAndStackedPaymentsAreIndependentInNestedSearchForks(bool stacked)
    {
        using var game = Game();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Mind's Eye");
        var land = (Permanent)game.Place(game.Alice, "Wastes");
        using (game.Game.EnterScope())
        {
            Fx.DrawCardsForTests(game.Bob, 1);
            if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        }
        var before = game.Alice.Zones.Hand.Count;
        var fork = Fork(game.Game, false);
        var child = Fork(fork.Game, true);
        using (child.Driver.Open()) await child.Driver.PriorityRoundAsync();
        Assert.Equal(before + 1, child.State.Players[0].Zones.Hand.Count);
        Assert.True(((Permanent)child.State.CardMap[land.InstanceId]).IsTapped);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(before, fork.State.Players[0].Zones.Hand.Count);
        Assert.False(((Permanent)fork.State.CardMap[land.InstanceId]).IsTapped);
        Assert.Equal(before, game.Alice.Zones.Hand.Count);
        Assert.False(land.IsTapped);

        static SandboxGame Fork(Majik.Core.Game.Game source, bool answer) =>
            SandboxGame.From(source.Players, new GameRandom(7126), _ =>
            {
                var agent = new ScriptedAgent { PlainAnswers = true };
                agent.QueueYesNo(answer);
                return agent;
            }, source.Services.Stack, source.Services.TurnState, EmbeddedCardRepository.Shared);
    }

    // CR 704.5a-b: the offer is legal even when its combined instructions would lose the game.
    [Theory]
    [InlineData(2, 1, false)]
    [InlineData(3, 0, false)]
    [InlineData(3, 1, true)]
    public async Task BotChecksBothInstructionsBeforeBuyingADraw(int life, int library, bool pay)
    {
        using var game = new TestGame();
        var player = game.Alice;
        game.Place(player, "Eye of Vecna");
        if (library > 0) game.Place(player, "Forest", ZoneType.Library);
        var land = (Permanent)game.Place(player, "Forest");
        game.Place(player, "Forest");
        game.SetTurn(player, StateMachine.StepStateType.Untap);
        using (game.Game.EnterScope()) player.LoseLife(player.LifeTotal - life);
        game.SetAgent(player, new Majik.Bot.BotPlayerAgent(player, new Majik.Bot.BotConfig("Burn", Strategy: "heuristic")));
        await game.BeginStepAsync(StateMachine.StepStateType.Upkeep);
        Assert.False(player.HasLost);
        Assert.Equal(pay, land.IsTapped);
        Assert.Equal(pay ? 1 : 0, player.Zones.Hand.Count);
        Assert.Equal(life - (pay ? 2 : 0), player.LifeTotal);
    }

    [Fact]
    public void OptionalCardsAreNotCountedAsForcedDraws()
    {
        using var game = Game();
        var source = game.Place(game.Alice, "Mind's Eye");
        var effect = TriggerProductGame.Frame("Whenever an opponent draws a card",
            "you may pay {1}. If you do, draw a card").Effect;
        var probe = new Majik.Core.Definitions.LibraryTakeProbe(game.Alice, source, 0, null, []);
        Assert.Equal(0, effect.CardsTakenFromLibrary(probe, game.Alice));
        var offer = Assert.IsType<Majik.Core.Definitions.EffectDef.MayPay>(effect);
        var paying = probe with { PayingFor = offer };
        Assert.Equal(1, effect.CardsTakenFromLibrary(paying, game.Alice));
        Assert.Equal(0, effect.CardsTakenFromLibrary(paying, game.Bob));
    }

    // A copied trigger is independent, and by the second resolution the last mana is gone (CR 707.2, 118.3).
    [Fact]
    public async Task AReplicatorAndItsCopyShareOnlyTheManaThatRemains()
    {
        using var game = Game();
        game.SetTurn(game.Alice);
        const string name = "Mishra's Self-Replicator";
        game.Place(game.Alice, name);
        game.Place(game.Alice, "Wastes");
        game.Place(game.Alice, "Wastes");
        var log = new DecisionLog();
        log.Attach(game.Game);
        for (var i = 1; i <= 2; i++)
        {
            var spell = game.Place(game.Alice, "Ornithopter", ZoneType.Hand);
            Assert.True(await game.CastAsync(game.Alice, spell));
            Assert.Equal(i, game.Services.Triggers.PendingCount);
            game.Script(game.Alice).QueueYesNo(true);
            await game.ResolveAsync();
            Assert.Equal(i, game.Alice.Zones.Battlefield.CardsView.OfType<Creature>().Count(c => c.IsToken && c.Name == name));
        }
        Assert.Equal(2, log.Entries.Count(e => e.Decision is YesNo { Offer: not null }));
    }

    [Fact]
    public async Task SpellbombStillSacrificesWithNoBasicToFindAndNoGreenForTheDraw()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        var bomb = game.Place(game.Alice, "Horizon Spellbomb");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island");
        var log = new DecisionLog();
        log.Attach(game.Game);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(bomb.Abilities.OfType<Abilities.ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, bomb.Zone);
        Assert.Empty(game.Alice.Zones.Hand.CardsView);
        Assert.DoesNotContain(log.Entries, e => e.Decision is YesNo { Offer: not null });
    }

    [Fact]
    public async Task SundialCannotSpendOneLandTwiceOrCountAnOpponentsLand()
    {
        using var game = Game();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Seer's Sundial");
        var first = (Permanent)game.Enter(game.Alice, "Wastes");
        await game.ResolveAsync();
        Assert.False(first.IsTapped);
        game.Enter(game.Bob, "Forest");
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        var before = game.Alice.Zones.Hand.Count;
        var second = (Permanent)game.Enter(game.Alice, "Forest");
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.True(first.IsTapped && second.IsTapped);
        Assert.Equal(before + 1, game.Alice.Zones.Hand.Count);
    }
}
