using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Dungeons;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DungeonRulesInAGameTests
{
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    [Validates("Dungeon Crawler", 2)]
    public async Task CrawlerCanReturnOnlyFromItsOwnersGraveyardOnTheirCompletion(int seats, bool accepts)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        await PlayGraveyardReturn(game, game.Alice, "Dungeon Crawler", accepts);
    }

    internal static bool IsGraveyardCompletion(string line) =>
        line == "Whenever you complete a dungeon, you may return this card from your graveyard to your hand.";

    internal static async Task PlayGraveyardReading(TestGame game, TriggeredAbilityDef? frame, bool sourceLeaves)
    {
        var builder = CardDefinition.Creature("Fixture Graveyard Explorer", "", 2, 1);
        if (frame is not null) builder.WithAbility(frame);
        var card = (Card)game.Place(game.Alice, DefinitionBuild.Build(builder.Build(), game.Alice), ZoneType.Graveyard);
        var you = game.Alice;
        game.Script(you).QueueYesNo(true);
        if (sourceLeaves)
        {
            // CR 701.49c: complete while the last room ability is pending, then move the source
            // before the separate graveyard trigger resolves.
            you.Venture.SetOutsideTheGame([DungeonGameBoard.Halls(false, 1)]);
            await game.Game.VentureAsync(you, VentureQuality.AnyDungeon, default);
            you.Venture.SetOutsideTheGame([]);
            await game.Game.VentureAsync(you, VentureQuality.AnyDungeon, default);
            using (game.Game.EnterScope())
                game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile);
            await game.ResolveAsync();
        }
        else
            await DungeonGameBoard.Finish(game, you);

        Assert.Equal(sourceLeaves ? ZoneType.Exile : ZoneType.Hand, card.Zone);
    }

    internal static async Task PlayGraveyardReturn(TestGame game, Player you, string cardName, bool accepts)
    {
        var crawler = await game.EnterAsync(you, cardName);
        game.Leave(crawler, ZoneType.Graveyard);
        var control = game.Place(you, cardName, ZoneType.Hand);
        game.Script(you).QueueYesNo(accepts);

        await DungeonGameBoard.Finish(game, game.Players.Last(seat => seat != you));
        Assert.Equal(ZoneType.Graveyard, crawler.Zone);
        Assert.Empty(game.Script(you).YesNoAsked);
        await DungeonGameBoard.Finish(game, you);

        Assert.Single(game.Script(you).YesNoAsked);
        Assert.Equal(accepts ? ZoneType.Hand : ZoneType.Graveyard, crawler.Zone);
        Assert.Equal(ZoneType.Hand, control.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CopyCanTakeInitiativeForAnotherSeatAndAdvanceItsExistingDungeon(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var taken = game.Record<InitiativeTakenEvent>();
        var source = await game.EnterAsync(game.Alice, "Aarakocra Sneak");
        game.Bob.Venture.SetOutsideTheGame([DungeonGameBoard.Halls(false)]);
        await game.Game.VentureAsync(game.Bob, VentureQuality.AnyDungeon, default);

        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var first = game.Services.Stack.TargetableEntries().OfType<StackEntry>().SingleOrDefault(entry =>
                entry.Object is TriggeredAbility ability && ability.Source == source);
            if (first is not null)
                Assert.NotNull(OntoTheStack.TryCopyTrigger(game.Services.Stack, first, game.Bob, game.Services.EventBus));
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        Assert.Equal([game.Bob, game.Alice], taken.Select(ev => ev.Taker));
        Assert.Same(game.Alice, game.Game.Initiative);
        Assert.Equal(1, game.Bob.Venture.Current?.Room);
        Assert.Equal(DungeonCatalog.Undercity, game.Alice.Venture.Current?.Definition);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACompletedDungeonOnlyEnablesItsPlayersStaticAbilities(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var stalker = (Permanent)game.Place(game.Alice, "Gloom Stalker");
        var gargoyle = (Permanent)game.Place(game.Alice, "Cloister Gargoyle");
        Assert.False(Combat.CombatAbilities.HasDoubleStrike(stalker));
        Assert.Equal(0, gargoyle.GetEffectivePower());
        await DungeonGameBoard.Finish(game, game.Bob);
        Assert.False(Combat.CombatAbilities.HasDoubleStrike(stalker));
        Assert.Equal(0, gargoyle.GetEffectivePower());

        await DungeonGameBoard.Finish(game, game.Alice);

        Assert.True(Combat.CombatAbilities.HasDoubleStrike(stalker));
        Assert.Equal(3, gargoyle.GetEffectivePower());
        Assert.True(Combat.CombatAbilities.HasFlying(gargoyle));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SeerChecksTheInitiativeAtTheEndStepAndAgainAtResolution(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        DungeonGameBoard.Arrange(game);
        game.SetTurn(game.Alice);
        var seer = (Permanent)await game.EnterAsync(game.Alice, "Passageway Seer");
        await game.ResolveAsync();
        Assert.Same(game.Alice, game.Game.Initiative);

        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(1, seer.Counters.Count(CounterType.PlusOnePlusOne));

        game.SetTurn(game.Alice, turn: 2);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.End, _ =>
        {
            game.Game.TakeInitiative(game.Bob);
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.End);
        Assert.Same(game.Bob, game.Game.Initiative);
        Assert.Equal(1, seer.Counters.Count(CounterType.PlusOnePlusOne));

        game.SetTurn(game.Alice, turn: 3);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(1, seer.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsUseForgeOnlyWhenTheyHaveAHelpfulTarget(bool client, bool hasOwnCreature)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        var enemy = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var own = hasOwnCreature ? (Permanent)game.Place(game.Alice, "Grizzly Bears") : null;
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 727, Strategy: "heuristic"))
            : new HeuristicBotAgent());

        await game.Game.VentureAsync(game.Alice, VentureQuality.Undercity, default);
        await game.ResolveAsync();
        await game.Game.VentureAsync(game.Alice, VentureQuality.Undercity, default);
        await game.ResolveAsync();

        Assert.Equal(hasOwnCreature ? 1 : 2, game.Alice.Venture.Current?.Room);
        Assert.Equal(0, enemy.Counters.Count(CounterType.PlusOnePlusOne));
        if (own is not null) Assert.Equal(2, own.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, game.Services.Decisions.FallbacksTaken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsUseTheTrapAgainstAnOpponent(bool client)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Grizzly Bears");
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 727))
            : new HeuristicBotAgent());
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        for (var step = 0; step < 3; step++)
        {
            await game.Game.VentureAsync(game.Alice, VentureQuality.Undercity, default);
            await game.ResolveAsync();
        }

        Assert.Equal(3, game.Alice.Venture.Current?.Room);
        Assert.Equal(life[game.Alice], game.Alice.LifeTotal);
        Assert.Single(game.Players, player => life[player] - player.LifeTotal == 5);
        Assert.Equal(0, game.Services.Decisions.FallbacksTaken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAimAnUnblockedAttackerAtTheInitiative(bool client)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        DungeonGameBoard.Arrange(game);
        Assert.True(game.Game.TakeInitiative(game.Carol));
        await game.ResolveAsync();

        IPlayerAgent bot = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 727))
            : new HeuristicBotAgent();
        var attack = Assert.Single((await bot.DeclareAttackersAsync(game.Context(game.Alice), [attacker])).Attackers);
        Assert.Same(game.Carol, attack.DefendingPlayerOrPlaneswalker);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NeitherBotPaysForASecondVentureThatIsForbidden(bool client)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        DungeonGameBoard.Arrange(game);
        var map = game.Place(game.Alice, "Dungeon Map");
        var rule = CardDefinition.Creature("Fixture Dungeon Keeper", "", 1, 1)
            .WithAbility(Effects.RuleEffects.StaticVentureLimit()).Build();
        game.Place(game.Bob, (Card)DefinitionBuild.Build(rule, game.Bob));
        await game.Game.VentureAsync(game.Alice, VentureQuality.AnyDungeon, default);
        await game.ResolveAsync();
        game.AddMana(game.Alice, "3");
        var paid = Assert.Single(map.Abilities.OfType<ActivatedAbility>());

        IPlayerAgent bot = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 70149))
            : new HeuristicBotAgent();
        var choice = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        Assert.False(choice is PriorityAction.ActivateAbility activation && activation.Ability == paid);
        Assert.Equal(1, game.Alice.Venture.VenturesThisTurn);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ReversalVenturesWithNoAnnouncedTargetButNotWithAnIllegalOne(int seats, bool announceTarget)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        game.SetTurn(game.Alice);
        DungeonGameBoard.Arrange(game);
        var moves = game.Record<VentureMarkerMovedEvent>();
        var creature = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var reversal = game.Place(game.Alice, "Fates' Reversal", ZoneType.Hand);
        game.AddMana(game.Alice, reversal.ManaCost);

        if (!announceTarget) game.Script(game.Alice).QueueTargets([]);
        Assert.True(await game.CastAsync(game.Alice, reversal, announceTarget ? [creature] : []));
        if (announceTarget)
            using (game.Game.EnterScope())
                await game.Services.Zones.MoveCardAsync(creature, ZoneType.Graveyard, ZoneType.Exile,
                    ResolutionContext.For(game.Alice, null, null, chosenTargets: null));
        await game.ResolveAsync();

        // CR 608.2b. Zero targets were legal to announce; an announced target that left stops the spell.
        Assert.Equal(announceTarget ? 0 : 1, moves.Count);
        Assert.Equal(announceTarget ? ZoneType.Exile : ZoneType.Graveyard, creature.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APathEntersOnALandVenturesAndGrantsTwoGreenMana(int seats)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        DungeonGameBoard.Arrange(game);
        var forest = (Permanent)game.Place(you, "Forest");
        var other = (Permanent)game.Place(you, "Plains");
        var aura = (Permanent)game.Place(you, "Find the Path", ZoneType.Hand);
        game.AddMana(you, aura.ManaCost);
        var moves = game.Record<VentureMarkerMovedEvent>();

        Assert.True(await game.CastAsync(you, aura, forest));
        await game.ResolveAsync();

        Assert.Same(forest, aura.AttachedTo);
        Assert.Same(you, Assert.Single(moves).Player);
        var mana = Assert.Single(Payment.AbilitiesOf(forest, game.Services.Effects), ability => ability.ManaGenerated.TotalValue == 2);
        Assert.Equal("{G}{G}", mana.ManaGenerated.ToBraceString());
        Assert.DoesNotContain(Payment.AbilitiesOf(other, game.Services.Effects), ability => ability.ManaGenerated.TotalValue > 1);
        Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(forest, mana)));
        Assert.Equal(2, you.ManaPool.Units.Count(unit => unit.Source == forest.Ref));
    }

    internal static bool HasSpellRider(string printed) => printed.EndsWith(". Venture into the dungeon.", StringComparison.Ordinal)
        && (printed.StartsWith("Counter target ", StringComparison.Ordinal) || printed.StartsWith("Return up to one target ", StringComparison.Ordinal));

    internal static async Task PlaySpellRider(string name, string printed, int seats)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        game.SetTurn(game.Alice);
        DungeonGameBoard.Arrange(game);
        var order = new List<string>();
        game.Services.EventBus.Subscribe<SpellCounteredEvent>(_ => order.Add("first"));
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Graveyard && move.ToZone == ZoneType.Hand) order.Add("first");
        });
        game.Services.EventBus.Subscribe<VentureMarkerMovedEvent>(move =>
        {
            Assert.Same(game.Alice, move.Player);
            order.Add("venture");
        });

        var counter = printed.StartsWith("Counter target ", StringComparison.Ordinal);
        var target = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        object aim;
        if (counter)
        {
            game.SetTurn(game.Bob);
            game.AddMana(game.Bob, "1G");
            Assert.True(await game.CastAsync(game.Bob, target));
            game.SetTurn(game.Alice);
            aim = game.Services.Stack.GetAll().Single();
        }
        else aim = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, spell.ManaCost);
        Assert.True(await game.CastAsync(game.Alice, spell, aim));
        await game.ResolveAsync();
        Assert.Equal(["first", "venture"], order);
    }
}
