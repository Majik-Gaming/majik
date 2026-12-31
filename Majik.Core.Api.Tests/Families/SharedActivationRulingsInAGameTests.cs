using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Whose permanent, target, mana and answer a shared activation uses (CR 602.2a, 109.5, 800.4a), and what a bot
/// pays for one or for a skipped turn.</summary>
[Trait("NotAGuard", "Plays printed shared abilities and skipped turns at the table.")]
public sealed class SharedActivationRulingsInAGameTests
{
    [Fact]
    public async Task HexproofIsReadForTheActivatorNotForThePermanentsController()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var monger = game.Place(game.Alice, "Scandalmonger");
        game.Place(game.Bob, "Leyline of Sanctity");
        game.Place(game.Bob, "Island", ZoneType.Hand);
        var ability = Shared(monger);

        // Bob's own hexproof stops the others, the Scandalmonger's controller included, but never himself.
        foreach (var activator in game.Players)
        {
            game.SetTurn(activator);
            game.AddMana(activator, "2");
            using var scope = game.Game.EnterScope();
            var targets = TargetEvaluator.Candidates(Assert.Single(ability.TargetRequests).Spec, game.Context(activator),
                new TargetChooser(activator, monger));
            Assert.Equal(activator == game.Bob, targets.Contains(game.Bob));
            Assert.Equal(game.Players.Count - (activator == game.Bob ? 0 : 1), targets.OfType<Player>().Count());
        }

        game.SetTurn(game.Bob);
        Assert.True(await game.ActivateAsync(game.Bob, ability, game.Bob));
        await game.ResolveAsync();
        Assert.Empty(game.Bob.Zones.Hand.GetCards());
    }

    [Fact]
    public async Task AGuestsActivationResolvesAfterThePermanentAndItsControllerHaveLeft()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var guest = game.Players[^1];
        var monger = game.Place(game.Alice, "Scandalmonger");
        game.Place(game.Bob, "Island", ZoneType.Hand);
        game.SetTurn(guest);
        game.AddMana(guest, "2");
        Assert.True(await game.ActivateAsync(guest, Shared(monger), game.Bob));

        // CR 800.4a, 113.7a: the permanent leaves with its owner. The guest's ability stays and resolves.
        game.Game.Leave(game.Alice, LeaveReason.Conceded);
        Assert.False(monger.IsPresentOnBattlefield);
        Assert.Same(guest, Assert.Single(game.Services.Stack.GetAll()).Controller);
        await game.ResolveAsync();
        Assert.Empty(game.Bob.Zones.Hand.GetCards());
    }

    [Fact]
    public async Task AStolenHiddenOrBlankPermanentInvitesExactlyWhileItHasTheAbility()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var guest = game.Players[^1];
        var source = (Permanent)game.Place(game.Alice, "Quicksilver Wall");
        var effects = game.Services.Effects;
        game.SetTurn(guest);
        foreach (var player in game.Players) game.AddMana(player, "4");

        void Offered(bool expected)
        {
            using var scope = game.Game.EnterScope();
            foreach (var player in game.Players)
                Assert.Equal(expected, PriorityLegalActions.Build(game.Context(player)).ActivatableAbilities
                    .Any(offer => offer.PermanentInstanceId == source.InstanceId));
        }

        Offered(true);
        var lost = AbilityEffects.LoseAll(source);
        effects.Register(lost);
        Offered(false);
        effects.Unregister(lost);
        source.MarkFaceDown();
        Offered(false);
        source.TurnFaceUp();
        Offered(true);

        // Stolen: its old controller is a guest now, and it still returns to its owner's hand.
        effects.Register(ControlEffects.Gain(source, game.Bob));
        Assert.Same(game.Bob, source.Controller);
        Offered(true);
        Assert.True(await game.ActivateAsync(guest, Shared(source)));
        await game.ResolveAsync();
        Assert.Same(source, Assert.Single(game.Alice.Zones.Hand.GetCards()));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public async Task BotsRepeatABurnerUntilItWinsAndPayForEachActivationAlone(int life, bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 2);
        using var scope = game.Game.EnterScope();
        var guest = game.Players[^1];
        var monger = game.Place(game.Alice, "Warmonger");
        var bot = Bot(guest, client);
        game.SetAgent(guest, bot);
        for (var i = 0; i < 2 * life; i++) game.Place(guest, "Wastes");
        game.Alice.LoseLife(game.Alice.LifeTotal - life);
        game.SetTurn(guest);

        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(guest)));
        Assert.Same(monger, action.Ability.Source);
        guest.Zones.Battlefield.CardsView.OfType<Permanent>().Last().Tap();
        Assert.Equal(PriorityAction.Pass,
            await Bot(guest, client).ChoosePriorityActionAsync(game.Context(guest)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotWithManyLandsJudgesTwentyActivations(bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 2);
        using var scope = game.Game.EnterScope();
        var guest = game.Players[^1];
        var monger = game.Place(game.Alice, "Warmonger");
        for (var i = 0; i < 40; i++) game.Place(guest, "Wastes");
        guest.GainLife(10);
        game.Alice.LoseLife(game.Alice.LifeTotal - 15);
        game.SetTurn(guest);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await Bot(guest, client).ChoosePriorityActionAsync(game.Context(guest)));
        Assert.Same(monger, action.Ability.Source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LifelinkOnABurnerDoesNotKeepItsGuestAlive(bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 2);
        using var scope = game.Game.EnterScope();
        var guest = game.Players[^1];
        var monger = (Permanent)game.Place(game.Alice, "Warmonger");
        game.Services.Effects.Register(AbilityEffects.Grant(monger, "Lifelink"));
        Assert.True(CombatAbilities.HasLifelink(monger));
        for (var i = 0; i < 4; i++) game.Place(guest, "Wastes");
        guest.LoseLife(guest.LifeTotal - 2);
        game.Alice.LoseLife(game.Alice.LifeTotal - 2);
        game.SetTurn(guest);
        Assert.Equal(PriorityAction.Pass, await Bot(guest, client).ChoosePriorityActionAsync(game.Context(guest)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASecondSeatDoesNotPayForAShrinkThatIsAlreadyWaiting(bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        using var scope = game.Game.EnterScope();
        var soldier = (Permanent)game.Place(game.Alice, "Flailing Soldier");
        soldier.MarkDamage(1);
        game.SetTurn(game.Alice, StepStateType.End);
        foreach (var guest in game.Players.Skip(1)) game.AddMana(guest, "1");

        var first = Assert.IsType<PriorityAction.ActivateAbility>(await Bot(game.Bob, client).ChoosePriorityActionAsync(game.Context(game.Bob)));
        Assert.Same(soldier, first.Ability.Source);
        Assert.True(await game.ActAsync(game.Bob, first));
        foreach (var guest in game.Players.Skip(2))
            Assert.Equal(PriorityAction.Pass, await Bot(guest, client).ChoosePriorityActionAsync(game.Context(guest)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, soldier.Zone);
    }

    [Theory]
    [InlineData(4, 0, false)]
    [InlineData(4, 0, true)]
    [InlineData(3, 1, false)]
    [InlineData(3, 1, true)]
    [InlineData(1, 2, false)]
    [InlineData(1, 2, true)]
    public async Task ABotDiscardsToAnAttackingProwlerOnlyAsOftenAsItNeedsToLive(int life, int discards, bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 2);
        using var scope = game.Game.EnterScope();
        var prowler = (Permanent)game.Place(game.Alice, "Oona's Prowler");
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Colossal Dreadmaw", ZoneType.Hand);
        game.Bob.LoseLife(game.Bob.LifeTotal - life);
        game.SetTurn(game.Alice, StepStateType.DeclareBlockers);
        var combat = game.Game.BeginCombat(game.Alice);
        combat.DeclareAttackers([new(prowler, game.Bob)]);
        combat.DeclareBlockers([]);

        var bot = Bot(game.Bob, client);
        for (var i = 0; i < discards; i++)
        {
            var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Bob)));
            Assert.Same(prowler, action.Ability.Source);
            Assert.True(await game.ActAsync(game.Bob, action));
            Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context(game.Bob)));
            await game.ResolveAsync();
        }
        Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context(game.Bob)));
        Assert.Equal(3 - discards, game.Bob.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BotsCastEaterOfDaysUnlessTheSkippedTurnsLoseTheGame(int seats, bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        using var scope = game.Game.EnterScope();
        var eater = game.Place(game.Alice, "Eater of Days", ZoneType.Hand);
        game.AddMana(game.Alice, "4");
        game.SetTurn(game.Alice);
        game.Place(game.Players[^1], "Grizzly Bears");
        var cast = Assert.IsType<PriorityAction.CastSpell>(await Bot(game.Alice, client).ChoosePriorityActionAsync(game.Context()));
        Assert.Same(eater, cast.Card);

        // The Eater stops one attacker in each combat: 8 damage gets past it in the first, 5 more in the next.
        for (var i = 0; i < 3; i++) game.Place(game.Players[^1], "Hill Giant");
        Assert.Same(eater, Assert.IsType<PriorityAction.CastSpell>(
            await Bot(game.Alice, client).ChoosePriorityActionAsync(game.Context())).Card);
        game.Alice.LoseLife(10);
        Assert.Equal(PriorityAction.Pass, await Bot(game.Alice, client).ChoosePriorityActionAsync(game.Context()));
    }

    [Theory]
    [InlineData("Grizzly Bears", 0, false, false)]
    [InlineData("Grizzly Bears", 0, false, true)]
    [InlineData("Grizzly Bears", 1, false, false)]
    [InlineData("Grizzly Bears", 1, false, true)]
    [InlineData("Colossal Dreadmaw", 2, true, false)]
    [InlineData("Colossal Dreadmaw", 2, true, true)]
    public async Task BotsKickWaterspoutElementalOnlyForMoreThanATurn(string foe, int creatures, bool kicks, bool client)
    {
        foreach (var mine in new[] { false, true })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: 2);
            using var scope = game.Game.EnterScope();
            var elemental = game.Place(game.Alice, "Waterspout Elemental", ZoneType.Hand);
            for (var i = 0; i < 7; i++) game.Place(game.Alice, "Island");
            for (var i = 0; i < creatures; i++) game.Place(mine ? game.Alice : game.Bob, foe);
            game.SetTurn(game.Alice);
            var cast = Assert.IsType<PriorityAction.CastSpell>(await Bot(game.Alice, client).ChoosePriorityActionAsync(game.Context()));
            Assert.Same(elemental, cast.Card);
            // The engine's own bot casts every creature with a mana kicker unkicked.
            Assert.Equal(kicks && !mine && client, cast.AdditionalCosts?.Any(cost => cost is KickerAdditionalCost) == true);
        }
    }

    private static ActivatedAbility Shared(ICard card) =>
        Assert.Single(card.Abilities.OfType<ActivatedAbility>(), ability => ability.AnyPlayerMayActivate);

    private static IPlayerAgent Bot(Player player, bool client) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 27)) : new HeuristicBotAgent();
}
