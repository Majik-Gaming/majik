using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed partial class ExaltedInAGameTests
{
    private const string Noble = "Noble Hierarch";
    private const string Memnite = "Memnite";

    [Theory]
    [InlineData("Cloudshift")]
    [InlineData("Ephemerate")]
    public async Task AReturnedAttackerIsANewObject_AndCanAttackAloneAgain(string blink)
    {
        var table = LiveTable.Create(new Seat(Hand: [blink], Battlefield: [Noble, Memnite, "Plains"]), new Seat());
        using var facade = table.Facade;
        var attacker = Find(table, Memnite);
        var original = attacker.Ref;
        table.Attack.Add(attacker.InstanceId);
        table.PreferTargets.Add(attacker.InstanceId);
        // Decline rebound so the same returned object makes the next attack.
        table.YesNoAnswer = false;
        var bonuses = new List<(int Power, int Toughness, bool Attacking)>();
        facade.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (IsExalted(e.StackObject)) bonuses.Add((attacker.Power, attacker.Toughness, attacker.IsAttacking()));
        });
        var cast = false;

        await table.RunAsync(_ =>
        {
            if (cast || !ExaltedOnStack(facade).Any()) return null;
            cast = true;
            return LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, blink));
        }, maxTurns: 3);

        Assert.Empty(table.Problems);
        Assert.True(cast);
        Assert.NotEqual(original, attacker.Ref);
        Assert.Equal([(1, 1, false), (2, 2, true)], bonuses);
        Assert.Equal(18, table.Bob.LifeTotal);
        Assert.Equal((1, 1), Pt(attacker));
    }

    [Theory]
    [InlineData(false, Noble, "Ignoble Hierarch", "Cathedral of War")]
    [InlineData(true, "Sublime Archangel", Memnite, "Ornithopter")]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, Noble, "Exalted")]
    public async Task EachInstanceResolvesSeparately_AndTheBonusesEndAtCleanup(
        bool granted, string first, string second, string third)
    {
        var table = LiveTable.Create(new Seat(Battlefield: granted ? [first, second, third] : [first, second, third, Memnite]),
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]));
        using var facade = table.Facade;
        var attacker = Find(table, Memnite);
        var bolt = table.In(table.Bob, ZoneType.Hand, "Lightning Bolt");
        table.Attack.Add(attacker.InstanceId);
        table.PreferTargets.Add(attacker.InstanceId);
        var sources = new List<string>();
        var powers = new List<(int, int)>();
        facade.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is not TriggeredAbility { KeywordName: "Exalted" } ability) return;
            sources.Add(((Permanent)ability.Source).Name);
            powers.Add(Pt(attacker));
        });
        (int Power, int Toughness, int Damage) endStep = default;
        facade.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType == StepStateType.End) endStep = (attacker.Power, attacker.Toughness, attacker.MarkedDamage);
        });

        await table.RunAsync(_ => null, _ => facade.CurrentPhase == StepStateType.PostCombatMain && bolt.Zone == ZoneType.Hand
            ? LiveTable.Cast(bolt) : null);

        Assert.Empty(table.Problems);
        Assert.Equal(new[] { first, second, third }.Order(), sources.Order());
        Assert.Equal([(2, 2), (3, 3), (4, 4)], powers);
        Assert.Equal(16, table.Bob.LifeTotal);
        Assert.Equal((4, 4, 3), endStep);
        Assert.Equal((1, 1), Pt(attacker));
        Assert.Equal(0, attacker.MarkedDamage);
    }

    [Fact]
    public async Task TwoPendingFiringsReplayInOrder_AndBothEndAtCleanup()
    {
        static GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: [Noble, "Ardent Plea", Memnite]), new Seat(), new Seat()).Facade;
        static Creature Attacker(GameFacade game) => game.Alice.Zones.Battlefield.GetCards()
            .OfType<Creature>().Single(c => c.Name == Memnite);

        using var facade = Position();
        var attacker = Attacker(facade);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = facade.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await facade.StartFullGameAsync(firstPlayerSlot: 0, rng: new Majik.Core.Random.GameRandom(1))
            .WaitAsync(HangGuard.Bound);
        // Play through the wire so opening hands and the cleanup discard are replayable commands.
        var pending = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (ExaltedOnStack(facade).Count() != 2 || !pending.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
        {
            var command = pending.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
                ? new DeclareAttackersCommand([new(attacker.InstanceId, facade.Bob.Id)])
                : SnapshotReplayTests.NextCommand(facade, pending);
            await facade.SubmitAsync(command with { PlayerId = pending.PlayerId }).WaitAsync(HangGuard.Bound);
            pending = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }

        var snapshot = facade.SaveSnapshot();
        var order = StackOrder(facade);
        var handSize = facade.Alice.Zones.Hand.Count;
        Assert.Equal((1, 1), Pt(attacker));
        Assert.All(order, item => Assert.Equal(facade.Alice.Name, item.Controller));
        var originalResults = RecordBonuses(facade, attacker);
        var originalCommands = await FinishThroughCleanup(facade, prompts.Reader, pending.PlayerId);
        Assert.Equal([(2, 2), (3, 3)], originalResults);
        Assert.Equal((1, 1), Pt(attacker));

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
        using var replay = await GameFacade.FromSnapshot(saved, Position).WaitAsync(HangGuard.Bound);
        var rebuilt = Attacker(replay);
        Assert.Equal(order, StackOrder(replay));
        Assert.Equal(handSize, replay.Alice.Zones.Hand.Count);
        Assert.Equal((1, 1), Pt(rebuilt));
        Assert.All(ExaltedOnStack(replay), t => Assert.Same(rebuilt, t.TriggeringObject?.Card));
        var replayResults = RecordBonuses(replay, rebuilt);
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replaySubscription = replay.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p));
        var replaySeat = replay.Seats.Single(s => replay.RemoteAgentOf(s.Id).HasPending).Id;
        var replayCommands = await FinishThroughCleanup(replay, replayPrompts.Reader, replaySeat);

        Assert.Equal(originalResults, replayResults);
        Assert.Equal(17, facade.Bob.LifeTotal);
        Assert.Equal(facade.Bob.LifeTotal, replay.Bob.LifeTotal);
        Assert.Equal((1, 1), Pt(rebuilt));
        Assert.Equal(Commands(facade, originalCommands), Commands(replay, replayCommands));

        static (string Source, string Controller)[] StackOrder(GameFacade game) =>
            ExaltedOnStack(game).Select(t => (((Permanent)t.Source).Name, t.Controller.Name)).ToArray();
        static string[] Commands(GameFacade game, IReadOnlyList<LoggedCommand> log)
        {
            var seats = game.Seats.Select(seat => seat.Id).ToArray();
            return log.Select(entry => JsonSerializer.Serialize(new
            {
                Kind = entry.Command.GetType().Name,
                Seat = Array.IndexOf(seats, entry.Command.PlayerId),
                entry.Operands,
            })).ToArray();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExaltedUsesTheWholeDeclarationAcrossDefenders(bool twoAttackers)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Noble, Memnite, "Grizzly Bears"]), new Seat(),
            new Seat(Battlefield: [Noble]));
        using var facade = table.Facade;
        var first = Find(table, twoAttackers ? "Grizzly Bears" : Memnite);
        var second = Find(table, Memnite);
        var sources = new List<Permanent>();
        facade.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (IsExalted(e.Ability)) sources.Add((Permanent)e.Ability.Source);
        });
        table.AttackAnswer = _ => new DeclareAttackersCommand(twoAttackers
            ? [new(first.InstanceId, table.Bob.Id), new(second.InstanceId, table.Carol.Id)]
            : [new(first.InstanceId, table.Bob.Id)]);

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        if (twoAttackers) Assert.Empty(sources);
        else Assert.Same(table.Alice, Assert.Single(sources).Controller);
        Assert.Equal(18, table.Bob.LifeTotal);
        Assert.Equal(twoAttackers ? 19 : 20, table.Carol.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcessionRemovesTheLeaversTrigger_ButNotAnOpponentsTrigger(bool defenderLeaves)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Noble, Memnite]), new Seat(), new Seat());
        using var facade = table.Facade;
        var attacker = Find(table, Memnite);
        table.Attack.Add(attacker.InstanceId);
        var bonuses = RecordBonuses(facade, attacker);
        var leaver = defenderLeaves ? table.Bob : table.Alice;
        Task? concession = null;
        table.CancelPrompt = _ =>
        {
            if (concession is not null || !ExaltedOnStack(facade).Any()) return false;
            concession = facade.ConcedeAsync(leaver.Id);
            return true;
        };

        await table.RunAsync(_ => null);

        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.Empty(table.Problems);
        Assert.True(leaver.HasLost);
        Assert.Equal(defenderLeaves ? [(2, 2)] : Array.Empty<(int, int)>(), bonuses);
        Assert.Equal(20, table.Bob.LifeTotal);
        Assert.Equal(20, table.Carol.LifeTotal);
    }

    private static async Task<IReadOnlyList<LoggedCommand>> FinishThroughCleanup(
        GameFacade game, ChannelReader<PromptDto> prompts, Guid seat)
    {
        int? commandsThroughCleanup = null;
        game.EventBus.Subscribe<TurnStartedEvent>(e =>
        {
            if (e.TurnNumber == 2) commandsThroughCleanup = game.Log.Count;
        });
        GameCommand command = new PassPriorityCommand();
        while (commandsThroughCleanup is null)
        {
            await game.SubmitAsync(command with { PlayerId = seat }).WaitAsync(HangGuard.Bound);
            var prompt = await prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (commandsThroughCleanup is not null) break;
            seat = prompt.PlayerId;
            command = SnapshotReplayTests.NextCommand(game, prompt);
        }
        return game.Log.Through(commandsThroughCleanup.Value);
    }

    private static Creature Find(LiveTable table, string name) => (Creature)table.In(table.Alice, ZoneType.Battlefield, name);
    private static (int, int) Pt(Creature creature) => (creature.Power, creature.Toughness);
    private static bool IsExalted(object ability) => ability is TriggeredAbility { KeywordName: "Exalted" };
    private static IEnumerable<TriggeredAbility> ExaltedOnStack(GameFacade facade) =>
        facade.LiveStack.GetAll().OfType<TriggeredAbility>().Where(IsExalted);

    private static List<(int, int)> RecordBonuses(GameFacade facade, Creature attacker)
    {
        var bonuses = new List<(int, int)>();
        facade.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (IsExalted(e.StackObject)) bonuses.Add(Pt(attacker));
        });
        return bonuses;
    }
}
