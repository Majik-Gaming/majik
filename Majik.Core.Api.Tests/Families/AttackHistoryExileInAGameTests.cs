using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttackHistoryExileInAGameTests
{
    internal const string Worf = "Worf, Defiant Commander";
    private const string Line = "Battlefront — Whenever you attack, exile the top X cards of your library, "
        + "where X is the number of opponents you attacked this turn. Until the end of your next turn, you may play those cards.";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDeclarationExilesOneCardPerOpponentAttacked(int seats)
    {
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(Line, TriggeredLineFamily.Host("Source"), out _);
        Assert.NotNull(frame);
        var effect = Assert.IsType<EffectDef.ExileTopForPlay>(frame.Effect);
        Assert.IsType<QuantityDef.OpponentsAttackedThisTurn>(effect.Count);
        Assert.Equal(ExilePlayExpiry.EndOfYourNextTurn, effect.Expiry);

        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
        var source = CardDefinition.Creature("Source", "{R}", 2, 2).WithAbility(frame).Build();
        game.Place(game.Alice, DefinitionBuild.Build(source, game.Alice));
        var attacks = game.Players.Skip(1).Select(defender =>
        {
            var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            creature.ClearSummoningSickness();
            return new AttackerDeclaration(creature, defender);
        }).ToArray();
        game.Script(game.Alice).QueueAttackers(new CombatPlan(attacks));

        await game.RunTurnAsync(game.Alice);

        var cards = game.Alice.Zones.Exile.GetCards().Cast<Card>().ToArray();
        Assert.Equal(seats - 1, cards.Length);
        Assert.All(cards, card => Assert.Same(game.Alice, card.RuntimeExileLandPlayAllowedPlayer));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheEntryTokenCanAttack_AndBothKindsOfCardUseTheirNormalRules(int seats)
    {
        using var game = Table(seats, ["Forest", "Grizzly Bears", "Forest", "Forest"]);
        var you = game.Alice;
        var source = game.Place(you, Worf, ZoneType.Hand);
        // Cast from hand and attack in the same turn using the token's haste.
        game.AddMana(you, "2RWB");
        game.SetTurn(you);
        Assert.True(await game.CastAsync(you, source));
        await game.ResolveAsync();
        var token = Assert.Single(you.Zones.Battlefield.GetCards().OfType<Permanent>(), p => p.IsToken);
        Assert.Equal(2, token.GetEffectivePower());
        Assert.Equal(1, token.GetEffectiveToughness());
        Assert.True(token.HasEffectiveKeyword("Haste"));

        // RunTurn draws the first Forest before combat. A second attacker at a distinct opponent adds the land in four seats.
        var attacks = new List<AttackerDeclaration> { new(token, game.Bob) };
        if (seats == 4) attacks.Add(new(PutAttacker(game), game.Carol));
        game.Script(you).QueueAttackers(new CombatPlan(attacks));
        await game.RunTurnAsync(you);
        var batch = you.Zones.Exile.GetCards().Cast<Card>().ToArray();
        var bear = Assert.Single(batch, card => card.Name == "Grizzly Bears");
        Assert.Same(you, bear.RuntimeExileCastAllowedCaster);

        game.SetTurn(you, StepStateType.BeginningOfCombat, turn: 3);
        var cast = new PriorityAction.CastSpell(bear, [], AlternativeCost:
            new ExileCastAlternativeCost("from exile", bear.RuntimeExileCastCost!));
        game.AddMana(you, "1G");
        Assert.False(await game.ActAsync(you, cast));
        game.SetTurn(you, StepStateType.PostCombatMain, turn: 3);
        you.EmptyManaPool();
        Assert.False(await game.ActAsync(you, cast));
        if (seats == 4)
        {
            var land = Assert.Single(batch, card => card.Name == "Forest");
            Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(land)));
            Assert.False(await game.ActAsync(you, new PriorityAction.PlayLand(
                game.Place(you, "Forest", ZoneType.Hand))));
        }
        game.AddMana(you, "1G");
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
    }

    [Theory]
    [InlineData(5, 4)]
    [InlineData(4, 3)]
    [SecondEffectCase]
    public async Task RepeatedAttacksCountDepartedOpponentsAndStopAtTheEndOfTheLibrary(int library, int moved)
    {
        using var game = Table(4, [.. Enumerable.Repeat("Forest", library)]);
        var you = game.Alice;
        game.Place(you, Worf);
        var attacker = PutAttacker(game);
        var walker = game.Place(game.Bob, new Planeswalker("Test walker", "", 4));
        foreach (var defender in new object[] { walker, game.Bob, game.Bob, game.Carol })
            game.Script(you).QueueAttackers(new CombatPlan([new(attacker, defender)]));
        for (var i = 0; i < 3; i++) game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType == StepStateType.EndOfCombat) attacker.Untap();
        });
        var counts = new List<int>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType == StepStateType.DeclareBlockers) counts.Add(you.Zones.Exile.GetCards().Count());
        });
        // Leave after the second attack on Bob has resolved. His seat remains in the final attack's history.
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType == StepStateType.EndOfCombat && counts.Count == 3)
                game.Game.Leave(game.Bob, LeaveReason.Conceded);
        });
        await game.RunTurnAsync(you);
        Assert.Equal([0, 1, 2, moved], counts);
        Assert.False(game.Bob.IsInGame);
        Assert.Empty(you.Zones.Library.GetCards());
        Assert.False(you.HasLost);
    }

    [Fact]
    public async Task AnExtraTurnExpiresOnlyTheFirstBatch_AndAForkHasItsOwnDeadlines()
    {
        using var game = Table(2, [.. Enumerable.Repeat("Forest", 12)]);
        var you = game.Alice;
        game.Place(you, Worf);
        var attacker = PutAttacker(game);
        foreach (var _ in Enumerable.Range(0, 2))
            game.Script(you).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Services.ExtraTurns.EnqueueExtraTurn(you);
        await game.PlayOnAsync(you, turn: 2, lastTurn: 3);

        var exiled = you.Zones.Exile.GetCards().Cast<Card>().ToArray();
        Assert.Equal(2, exiled.Length);
        Assert.Single(exiled, card => card.RuntimeExileCastAllowedCaster is null);
        var held = Assert.Single(exiled, card => ReferenceEquals(card.RuntimeExileCastAllowedCaster, you));
        var permission = Assert.Single(StateSnapshotter.SnapshotCard(held, you).Abilities, a => a.Kind == "Permission");
        Assert.Contains("until the end of your next turn", permission.Description, StringComparison.Ordinal);
        Assert.DoesNotContain(StateSnapshotter.SnapshotCard(held, game.Bob).Abilities, a => a.Kind == "Permission");

        var fork = SandboxGame.From(game.Game.Players, new GameRandom(7), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        var forkedYou = fork.Game.Players[0];
        var copy = forkedYou.Zones.Exile.GetCards().Cast<Card>().Single(card => card.InstanceId == held.InstanceId);
        Assert.Same(forkedYou, copy.RuntimeExileCastAllowedCaster);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.RunTurnAsync(forkedYou, 4);
        Assert.Null(copy.RuntimeExileCastAllowedCaster);
        await game.RunTurnAsync(game.Bob, turn: 4);
        Assert.Same(you, held.RuntimeExileCastAllowedCaster);

        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(held, ZoneType.Exile, ZoneType.Hand, you);
            game.Services.Zones.MoveCard(held, ZoneType.Hand, ZoneType.Exile, you);
        }
        Assert.Null(held.RuntimeExileCastAllowedCaster);
        Assert.Null(held.RuntimeExileLandPlayAllowedPlayer);
        Assert.DoesNotContain(StateSnapshotter.SnapshotCard(held, you).Abilities, a => a.Kind == "Permission");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsUseTheExpiringLandInsteadOfTheHandLand(bool client)
    {
        using var game = Table(2, [.. Enumerable.Repeat("Forest", 12)]);
        var you = game.Alice;
        game.Place(you, Worf);
        game.Script(you).QueueAttackers(new CombatPlan([new(PutAttacker(game), game.Bob)]));
        await game.RunTurnAsync(you);
        var land = Assert.Single(you.Zones.Exile.GetCards());
        game.SetAgent(you, client ? new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: 31)) : new HeuristicBotAgent());
        await game.RunTurnAsync(you, turn: 3);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsUseTheExpiringSpellBeforeAnEqualSpellInHand(bool client)
    {
        using var game = Table(2, ["Forest", "Grizzly Bears", "Forest", "Forest"]);
        var you = game.Alice;
        game.Place(you, Worf);
        game.Place(you, "Forest");
        game.Place(you, "Forest");
        game.Script(you).QueueAttackers(new CombatPlan([new(PutAttacker(game), game.Bob)]));
        await game.RunTurnAsync(you);

        var bear = Assert.Single(you.Zones.Exile.GetCards());
        var inHand = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        game.SetAgent(you, client ? new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: 31)) : new HeuristicBotAgent());
        await game.RunTurnAsync(you, turn: 3);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.Equal(ZoneType.Hand, inHand.Zone);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task ASkippedTurnLeavesThePermissionOpenForTheTurnYouTake(int seats, bool plays)
    {
        using var game = Table(seats, [.. Enumerable.Repeat("Forest", 12)]);
        var you = game.Alice;
        game.Place(you, Worf);
        game.Script(you).QueueAttackers(new CombatPlan([new(PutAttacker(game), game.Bob)]));
        await game.RunTurnAsync(you);
        var land = Assert.IsAssignableFrom<Card>(Assert.Single(you.Zones.Exile.GetCards()));

        // CR 614.10: the turn between these two rounds is skipped, so nothing of it happens.
        var turn = 3;
        foreach (var opponent in game.Players.Skip(1).Concat(game.Players.Skip(1)).ToArray())
        {
            await game.RunTurnAsync(opponent, turn++);
            Assert.Same(you, land.RuntimeExileLandPlayAllowedPlayer);
            Assert.Contains("until the end of your next turn", Assert.Single(StateSnapshotter.SnapshotCard(land, you).Abilities,
                ability => ability.Kind == "Permission").Description, StringComparison.Ordinal);
        }

        string? lastDay = null;
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            lastDay = Assert.Single(StateSnapshotter.SnapshotCard(land, you).Abilities, a => a.Kind == "Permission").Description;
            return plays ? new PriorityAction.PlayLand(land) : PriorityAction.Pass;
        });
        await game.RunTurnAsync(you, turn);

        Assert.Contains("until end of turn", lastDay, StringComparison.Ordinal);
        Assert.Equal(plays ? ZoneType.Battlefield : ZoneType.Exile, land.Zone);
        Assert.Null(land.RuntimeExileLandPlayAllowedPlayer);
        Assert.Null(land.RuntimeExileCastAllowedCaster);
    }

    [Theory]
    [InlineData(false, "Forest")]
    [InlineData(true, "Forest")]
    [InlineData(false, "Grizzly Bears")]
    [InlineData(true, "Grizzly Bears")]
    public async Task BothBotsUseTheEarlierOfTwoDeadlinesFirst(bool client, string name)
    {
        using var game = Table(2, [.. Enumerable.Repeat("Forest", 12)]);
        var you = game.Alice;
        if (name != "Forest") foreach (var _ in Enumerable.Range(0, 2)) game.Place(you, "Forest");
        game.SetTurn(you, turn: 3);
        var later = (Card)game.Place(you, name, ZoneType.Exile);
        var sooner = (Card)game.Place(you, name, ZoneType.Exile);
        ExilePlayPermission.GrantUntil(later, you, PermittedCastPrice.ItsManaCost, ExilePlayExpiry.EndOfYourNextTurn, game.Services.EventBus);
        ExilePlayPermission.GrantUntil(sooner, you, PermittedCastPrice.ItsManaCost, ExilePlayExpiry.EndOfTurn, game.Services.EventBus);
        game.SetAgent(you, client ? new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: 31)) : new HeuristicBotAgent());

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, sooner.Zone);
        Assert.Equal(ZoneType.Exile, later.Zone);
    }

    [Fact]
    public async Task TwoPermissionsForTheSameLandStillAllowOnlyOnePlay()
    {
        using var game = Table(2, [.. Enumerable.Repeat("Forest", 12)]);
        var you = game.Alice;
        game.Place(you, Worf);
        game.Script(you).QueueAttackers(new CombatPlan([new(PutAttacker(game), game.Bob)]));
        await game.RunTurnAsync(you);
        var land = Assert.IsAssignableFrom<Card>(Assert.Single(you.Zones.Exile.GetCards()));
        ExilePlayPermission.GrantUntil(land, you, PermittedCastPrice.ItsManaCost, ExilePlayExpiry.EndOfTurn,
            game.Services.EventBus);
        await game.BeginStepAsync(StepStateType.Cleanup);
        Assert.Same(you, land.RuntimeExileLandPlayAllowedPlayer);
        game.SetTurn(you, turn: 3);
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(land)));
        Assert.False(await game.ActAsync(you, new PriorityAction.PlayLand(land)));
        Assert.Null(land.RuntimeExileLandPlayAllowedPlayer);
    }

    [Fact]
    [ProvesFamily("line." + TriggeredLineFamily.FamilyName, Scenario.LastKnownInformation, Partition = AttackHistoryExileRow.Name)]
    public async Task ARemovedSourceAndACopiedTriggerUseTheirOwnControllersAttackHistory()
    {
        using var game = Table(4, [.. Enumerable.Repeat("Forest", 12)]);
        var you = game.Alice;
        var source = game.Place(you, Worf);
        game.Script(you).QueueAttackers(new CombatPlan([new(PutAttacker(game), game.Bob), new(PutAttacker(game), game.Carol)]));
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var original = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
            OntoTheStack.CopyTriggeredMode(game.Services.Stack, original, game.Bob, game.Services.EventBus);
            game.Leave(source, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Empty(game.Bob.Zones.Exile.GetCards());
        Assert.Equal(2, you.Zones.Exile.GetCards().Count());
    }

    [Fact]
    [ProvesFamily("line." + TriggeredLineFamily.FamilyName, Scenario.Replacement, Partition = AttackHistoryExileRow.Name)]
    public async Task ACardSentToTheGraveyardByAReplacementGetsNoPermission()
    {
        using var game = Table(4, ["Forest", "Mountain", "Plains", "Island"]);
        var you = game.Alice;
        var redirected = (Card)you.Zones.Library.GetCards().ElementAt(1);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == redirected && move.ToZone == ZoneType.Exile,
            (move, _) => move with { ToZone = ZoneType.Graveyard }));
        game.Place(you, Worf);
        game.Script(you).QueueAttackers(new CombatPlan([new(PutAttacker(game), game.Bob), new(PutAttacker(game), game.Carol)]));

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Graveyard, redirected.Zone);
        Assert.Null(redirected.RuntimeExileLandPlayAllowedPlayer);
        var exiled = Assert.IsAssignableFrom<Card>(Assert.Single(you.Zones.Exile.GetCards()));
        Assert.Same(you, exiled.RuntimeExileLandPlayAllowedPlayer);
    }

    [Fact]
    public async Task SaveAndReplayKeepThePermissionAndOfferTheSameLand()
    {
        const int seed = 7219;
        GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: [Worf, "Grizzly Bears"], Library: ["Forest", "Forest", "Forest"]),
            new Seat(), new Seat(), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(maxTurns: 2, firstPlayerSlot: 0, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var bear = live.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == "Grizzly Bears");
            while (true)
            {
                var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (live.CurrentPhase == StepStateType.PostCombatMain && prompt.PlayerId == live.Alice.Id)
                {
                    var land = Assert.Single(live.Alice.Zones.Exile.GetCards());
                    Assert.Contains(land.InstanceId, prompt.LegalActions!.PlayableLandIds);
                    var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
                    using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
                    using var replay = await GameFacade.FromSnapshot(save, Position, _ => { }, stop.Token).WaitAsync(HangGuard.Bound);
                    var restored = Assert.Single(replay.Alice.Zones.Exile.GetCards().Cast<Card>());
                    Assert.Equal(land.InstanceId, restored.InstanceId);
                    Assert.Same(replay.Alice, restored.RuntimeExileLandPlayAllowedPlayer);
                    Assert.Equal(((Card)land).RuntimeExilePlayWindow, restored.RuntimeExilePlayWindow);
                    Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
                        StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));
                    return;
                }

                GameCommand command = prompt.ExpectedKinds[0] switch
                {
                    nameof(MulliganCommand) => new MulliganCommand(true),
                    nameof(DeclareAttackersCommand) => new DeclareAttackersCommand([new(bear.InstanceId, live.Bob.Id)]),
                    nameof(DeclareBlockersCommand) => new DeclareBlockersCommand([]),
                    _ => new PassPriorityCommand(),
                };
                await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            }
        }
        finally
        {
            await stop.CancelAsync();
        }
    }

    private static TestGame Table(int seats, string[] cards)
    {
        var others = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        return new TestGame(new TestSeat(Deck: cards), others, seats == 4 ? others : null, dave: seats == 4 ? others : null);
    }

    private static Permanent PutAttacker(TestGame game)
    {
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        return attacker;
    }
}
