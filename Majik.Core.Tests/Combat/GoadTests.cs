using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Cards.Types;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using RulesGame = Majik.Core.Game.Game;
using Xunit;

namespace Majik.Core.Tests.Combat;

public sealed partial class GoadTests
{
    private static TestGame Table(int seats = 3, int? seatingSeed = null)
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest"]);
        return new TestGame(deck, deck, seats >= 3 ? deck : null, dave: seats >= 4 ? deck : null,
            erin: seats >= 5 ? deck : null, seatingSeed: seatingSeed);
    }

    private static Creature Ready(TestGame table, Player player) =>
        table.Place(player, new Creature("Test creature", "", 2, 2));

    private static AttackRequest Request(RulesGame game, Player player, params Permanent[] attackers) =>
        new(player, attackers, game.Players, game.Services.Effects, game.Services.AttackRestrictions);

    private static CombatPlan At(Permanent creature, object defender) => new([new(creature, defender)]);

    private static void OnlyAttack(CombatPlan plan, Permanent creature, object defender)
    {
        var attack = Assert.Single(plan.Attackers);
        Assert.Same(creature, attack.Attacker);
        Assert.Same(defender, attack.DefendingPlayerOrPlaneswalker);
    }

    private static async Task Fight(TestGame table, Permanent creature, object? defender)
    {
        var attacker = creature.Controller!;
        var request = Request(table.Game, attacker, creature);
        var plan = request.Repair(CombatPlan.None);
        Assert.Null(request.Check(plan));
        var attacks = table.Record<CreatureAttacksEvent>();
        if (defender is null)
            Assert.Empty(plan.Attackers);
        else
            OnlyAttack(plan, creature, defender);
        table.Script(attacker).QueueAttackers(plan);

        await table.PlayOnAsync(attacker, turn: 2, lastTurn: 2);

        if (defender is null)
            Assert.Empty(attacks);
        else
        {
            var attack = Assert.Single(attacks);
            Assert.Same(creature, attack.Attacker);
            Assert.Same(defender, attack.DefendingPlayerOrPlaneswalker);
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task DistinctGoaderSeatsCountSeparately(int seats)
    {
        using var table = Table(seats);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var creature = Ready(table, a);
        var optional = Ready(table, a);
        var request = Request(table.Game, a, creature, optional);
        Assert.True(table.Game.Goad(b, creature));
        Assert.False(table.Game.Goad(b, creature));
        Assert.Equal(1, request.RequirementsObeyed(creature, b));
        Assert.Equal(2, request.RequirementsObeyed(creature, c));
        Assert.Equal(0, request.RequirementsObeyed(optional, c));
        Assert.Equal(2, request.RequirementsToObey);
        Assert.NotNull(request.Check(CombatPlan.None));
        Assert.NotNull(request.Check(At(creature, b)));
        Assert.Null(request.Check(At(creature, c)));
        OnlyAttack(request.Repair(CombatPlan.None), creature, c);

        Assert.True(table.Game.Goad(c, creature));
        Assert.Equal(3, request.RequirementsObeyed(creature, b));
        Assert.Equal(3, request.RequirementsObeyed(creature, c));
        var preferred = b;
        if (seats == 4)
        {
            preferred = table.Players[3];
            Assert.Equal(4, request.RequirementsObeyed(creature, preferred));
            Assert.NotNull(request.Check(At(creature, c)));
        }
        else
        {
            Assert.Null(request.Check(At(creature, b)));
            Assert.Null(request.Check(At(creature, c)));
        }

        creature.AddAbility(new KeywordAbility("AttacksEachCombat", creature, a));
        Assert.Equal(seats + 1, request.RequirementsToObey);
        OnlyAttack(request.Repair(CombatPlan.None), creature, preferred);
        await Fight(table, creature, preferred);
        Assert.False(optional.IsTapped);
        Assert.Equal(18, preferred.LifeTotal);
    }

    [Theory]
    [InlineData("goader", 1)]
    [InlineData("planeswalker", 1)]
    [InlineData("battle", 1)]
    [InlineData("forbidden", 0)]
    [InlineData("tax-other", 1)]
    [InlineData("tax-all", 0)]
    [InlineData("two-seats", 1)]
    public async Task RealRestrictionsAndOptionalTaxesSetTheFreeMaximum(string scenario, int maximum)
    {
        using var table = Table(scenario == "two-seats" ? 2 : 3);
        var a = table.Alice;
        var b = table.Bob;
        var creature = Ready(table, a);
        var registry = table.Services.AttackRestrictions;
        Assert.True(table.Game.Goad(b, creature));
        object? expected = b;
        switch (scenario)
        {
            case "goader":
                table.Place(table.Carol, "Island");
                table.Services.Effects.Register(RuleEffects.ForbidsAttackThisTurn(creature, AttackedKinds.Player,
                    ObjectFilter.For(PlayerRef.DefendingPlayer, ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Island)))));
                break;
            case "planeswalker":
                expected = table.Place(table.Carol, new Planeswalker("Test walker", "", 3));
                table.Services.Effects.Register(RuleEffects.ForbidsAttackThisTurn(creature, AttackedKinds.Player, ObjectFilter.Any));
                break;
            case "battle":
                table.Script(a).QueueChoice(_ => [table.Carol]);
                expected = await table.EnterAsync(a, "Invasion of Gobakhan // Lightshield Array");
                table.Services.Effects.Register(RuleEffects.ForbidsAttackThisTurn(creature, AttackedKinds.Player, ObjectFilter.Any));
                break;
            case "forbidden":
                expected = null;
                table.Services.Effects.Register(RuleEffects.ForbidsAttackThisTurn(creature, AttackedKinds.Any, ObjectFilter.Any));
                break;
            case "tax-all":
                expected = null;
                registry.Register(PayPerAttackerRestriction.FlatMana(b, ManaCost.Parse("1")));
                goto case "tax-other";
            case "tax-other":
                registry.Register(PayPerAttackerRestriction.FlatMana(table.Carol, ManaCost.Parse("1")));
                // The tax is payable, so this distinguishes optional payment from unpayable payment.
                table.Place(a, "Forest");
                break;
        }

        var request = Request(table.Game, a, creature);
        Assert.Equal(maximum, request.RequirementsToObey);
        if (expected is not null)
            Assert.Equal(maximum, request.RequirementsObeyed(creature, expected));
        await Fight(table, creature, expected);
        Assert.All(a.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.Name == "Forest"),
            forest => Assert.False(forest.IsTapped));
    }

    [Fact]
    public async Task GoadDoesNotMakeACreatureEligible()
    {
        using var table = Table();
        var a = table.Alice;
        var ready = Ready(table, a);
        var tapped = Ready(table, a);
        tapped.Tap();
        var sick = (Permanent)await table.EnterAsync(a, new Creature("New arrival", "", 2, 2));
        var defender = Ready(table, a);
        defender.AddAbility(new KeywordAbility("Defender", defender, a));
        foreach (var creature in new Permanent[] { ready, tapped, sick, defender })
            Assert.True(table.Game.Goad(table.Bob, creature));

        await Fight(table, ready, table.Carol);

        Assert.Equal(18, table.Carol.LifeTotal);
        Assert.False(sick.IsTapped);
        Assert.False(defender.IsTapped);
    }

    [Fact]
    public async Task ItMustAttackAgainInAnAdditionalCombatAfterUntapping()
    {
        using var table = Table();
        var a = table.Alice;
        var creature = Ready(table, a);
        Assert.True(table.Game.Goad(table.Bob, creature));
        table.Services.Registries.AdditionalCombats.EnqueueAdditional();
        table.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.EndOfCombat) creature.Untap();
        });
        var attacks = table.Record<CreatureAttacksEvent>();
        for (var combat = 0; combat < 2; combat++)
            table.Script(a).QueueAttackers(At(creature, table.Carol));

        await table.PlayOnAsync(a, turn: 2, lastTurn: 2);

        Assert.Equal(2, attacks.Count);
        Assert.All(attacks, attack => Assert.Same(table.Carol, attack.DefendingPlayerOrPlaneswalker));
        Assert.Equal(16, table.Carol.LifeTotal);
    }

    [Fact]
    public async Task ControlChangeAndResumeKeepGoad_AnExtraTurnOfTheGoaderEndsItBeforeTurnStarted()
    {
        using var table = Table(4);
        var (a, b, c, d) = (table.Alice, table.Bob, table.Carol, table.Players[3]);
        var creature = Ready(table, a);
        Assert.True(table.Game.Goad(b, creature));
        creature.ChangeController(c);
        Assert.Equal(2, Request(table.Game, c, creature).RequirementsObeyed(creature, d));

        // A goad applied during B's current turn must survive a mid-turn resume and cleanup.
        await table.PlayOnAsync(b, turn: 2, lastTurn: 2);
        Assert.Equal(2, Request(table.Game, c, creature).RequirementsObeyed(creature, d));

        table.Services.ExtraTurns.EnqueueExtraTurn(b);
        var starts = new List<(Player, int)>();
        table.Services.EventBus.Subscribe<TurnStartedEvent>(turn =>
            starts.Add((turn.Player, Request(table.Game, c, creature).RequirementsObeyed(creature, d))));
        await table.PlayOnAsync(a, turn: 3, lastTurn: 4);

        Assert.Equal([(b, 0)], starts);
    }

    [Fact]
    public async Task ADepartedGoaderPersistsThroughCombatUntilItsSeatWouldBegin()
    {
        using var table = Table(4);
        var (a, b, c, d) = (table.Alice, table.Bob, table.Carol, table.Players[3]);
        var creature = Ready(table, c);
        Assert.True(table.Game.Goad(b, creature));
        Assert.True(table.Game.Goad(d, creature));
        var conceded = table.Game.ConcedeWhenNextChecked(b);
        await table.ResolveAsync();
        await conceded;

        Assert.True(b.HasLost);
        var request = Request(table.Game, c, creature);
        Assert.Equal(4, request.RequirementsObeyed(creature, a));
        Assert.Equal(3, request.RequirementsObeyed(creature, d));
        Assert.DoesNotContain(b, request.Defenders);
        await Fight(table, creature, a);

        // Resume at A so B's absent seat is next. Only B's contribution ends.
        Assert.False(table.Game.Goad(d, creature));
        var starts = new List<(Player, int)>();
        table.Services.EventBus.Subscribe<TurnStartedEvent>(turn =>
            starts.Add((turn.Player, request.RequirementsObeyed(creature, a))));
        table.Script(c).QueueAttackers(At(creature, a));
        await table.PlayOnAsync(a, turn: 3, lastTurn: 4);

        Assert.Equal([(c, 2)], starts);
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#5324")]
    public void SkippingTheGoaderTurnDoesNotExpireTheDesignation() =>
        throw new NotSupportedException("This case needs the turn-skip replacement.");

    [Fact]
    public async Task ConcessionDuringTheAttackPromptRejectsTheStaleDefender()
    {
        using var table = Table(4);
        var a = table.Alice;
        var creature = Ready(table, a);
        Assert.True(table.Game.Goad(table.Bob, creature));
        table.SetAgent(a, new ConcedingDefenderAgent(table.Game, table.Carol, creature));
        var attacks = table.Record<CreatureAttacksEvent>();

        await table.PlayOnAsync(a, turn: 2, lastTurn: 2);

        Assert.Same(table.Players[3], Assert.Single(attacks).DefendingPlayerOrPlaneswalker);
    }

    private sealed class ConcedingDefenderAgent(RulesGame game, Player defender, Permanent creature)
        : StubAgent, IPlayerAgent
    {
        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext context, CancellationToken token) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<CombatPlan> DeclareAttackersAsync(GameContext context, IReadOnlyList<Permanent> eligible, CancellationToken token)
        {
            if (defender.HasLost) return Task.FromResult(At(creature, game.Players[3]));
            _ = game.ConcedeWhenNextChecked(defender);
            return Task.FromResult(At(creature, defender));
        }
    }

    [Fact]
    public async Task AShuffledGameForkKeepsGoadButControlBlinkAndExpiryAreIsolated()
    {
        using var table = Table(4, seatingSeed: 3);
        var (a, b, c, d) = (table.Alice, table.Bob, table.Carol, table.Game.PlayersAsSetUp[3]);
        var blinked = Ready(table, a);
        var stays = Ready(table, a);
        foreach (var creature in new[] { blinked, stays })
        {
            Assert.True(table.Game.Goad(b, creature));
            Assert.True(table.Game.Goad(c, creature));
        }
        var original = Request(table.Game, a, blinked, stays);
        var originalMask = RulesGame.GoadersOf(stays);
        var fork = SandboxGame.From(table.Players, new GameRandom(1), _ => new DeterministicBotAgent(),
            cardRepo: table.Services.Cards);
        var forkB = fork.State.PlayerFor(b);
        var forkD = fork.State.PlayerFor(d);
        var forkBlink = (Permanent)fork.State.CardMap[blinked.InstanceId];
        var forkStays = (Permanent)fork.State.CardMap[stays.InstanceId];
        Assert.Equal(originalMask, RulesGame.GoadersOf(forkStays));
        Assert.Equal(
            StateFingerprint.Of(table.Players, table.Services.Stack, table.Services.Triggers.PendingCount),
            StateFingerprint.Of(fork.Game.Players, fork.Game.Services.Stack, fork.Game.Services.Triggers.PendingCount));
        Assert.Equal(4, Request(fork.Game, fork.State.PlayerFor(a), forkBlink).RequirementsObeyed(forkBlink, forkD));

        forkStays.ChangeController(forkD);
        fork.Game.Services.Zones.MoveCardTo(forkBlink, ZoneType.Exile);
        fork.Game.Services.Zones.MoveCardTo(forkBlink, ZoneType.Battlefield);
        var forkJudge = Request(fork.Game, forkD, forkStays);
        Assert.Equal(0, forkJudge.RequirementsObeyed(forkBlink, forkD));
        Assert.Equal(3, forkJudge.RequirementsObeyed(forkStays, forkB));
        using (fork.Driver.Open()) await fork.Driver.RunTurnAsync(forkB, 3);

        Assert.Equal(2, forkJudge.RequirementsObeyed(forkStays, forkB));
        Assert.Equal(0u, RulesGame.GoadersOf(forkBlink));
        Assert.Equal(originalMask, RulesGame.GoadersOf(stays));
        Assert.Equal(4, original.RequirementsObeyed(blinked, d));
        Assert.Equal(4, original.RequirementsObeyed(stays, d));
        Assert.Same(a, stays.Controller);
    }

    [Fact]
    public async Task ReversingASacrificeRestoresTheGoadedObjectAndItsRequirements()
    {
        using var table = Table();
        var a = table.Alice;
        var creature = Ready(table, a);
        var source = Ready(table, a);
        var ability = new ActivatedAbility(source, a,
            costs: [AdditionalCost.Sacrifice(creature), AdditionalCost.Tap(creature)]);
        source.AddAbility(ability);
        table.SetTurn(a);
        Assert.True(table.Game.Goad(table.Bob, creature));
        var reference = creature.Ref;
        var moves = table.Record<CardMovedEvent>();

        Assert.False(await table.ActivateAsync(a, ability));

        Assert.Contains(moves, move => move.Departed?.Ref == reference && move.ToZone == ZoneType.Graveyard);
        Assert.Equal(reference, creature.Ref);
        Assert.Equal(2, Request(table.Game, a, creature).RequirementsToObey);
        await Fight(table, creature, table.Carol);
    }

    [Fact]
    public async Task FaceUpKeepsTheDesignationOnTheSameObjectUntilExpiry()
    {
        using var table = new TestGame(bob: new(Deck: ["Forest"]), carol: new());
        var a = table.Alice;
        var creature = table.Place(a, new Creature("Test creature", "", 2, 2), ZoneType.Library);
        var faceDown = Majik.Core.Effects.ManifestEffect.Resolve(a, table.Services.Zones)!;
        Assert.True(table.Game.Goad(table.Bob, faceDown));
        Assert.Same(creature, faceDown.TryTurnFaceUp(table.Services.Zones));
        var request = Request(table.Game, a, creature);
        Assert.Equal(2, request.RequirementsObeyed(creature, table.Carol));

        await table.RunTurnAsync(table.Bob);

        Assert.Equal(0, request.RequirementsObeyed(creature, table.Carol));
    }
}

[Trait("Category", "Guard")]
public sealed class GoadCardinalityGuardTests
{
    [Fact]
    public void OnlyOnePairPerSeatAcrossManyCreaturesAndCommittedMoves()
    {
        using var table = new TestGame(carol: new(), dave: new(), erin: new());
        var a = table.Alice;
        var creatures = Enumerable.Range(0, 16)
            .Select(_ => table.Place(a, new Creature("Test creature", "", 2, 2))).ToArray();
        var registry = table.Services.AttackRestrictions;
        Assert.Equal(0, registry.RequirementCount);
        foreach (var goader in table.Players.Skip(1))
        {
            foreach (var creature in creatures)
            {
                Assert.True(table.Game.Goad(goader, creature));
                Assert.False(table.Game.Goad(goader, creature));
            }
        }
        Assert.Equal(8, registry.RequirementCount);
        Assert.All(creatures, creature => Assert.Equal(7, registry.RequirementsObeyed(creature, table.Bob)));

        table.Leave(creatures[0], ZoneType.Exile);
        Assert.Equal(8, registry.RequirementCount);
        table.Services.Zones.MoveCardsTo(creatures.Skip(1).Select(card => new ZoneMove(card, ZoneType.Exile)).ToArray());

        Assert.Equal(0, registry.RequirementCount);
        table.Services.Zones.MoveCardTo(creatures[0], ZoneType.Battlefield);
        Assert.Equal(0, registry.RequirementsObeyed(creatures[0], table.Bob));
        Assert.True(table.Game.Goad(table.Bob, creatures[0]));
        Assert.Equal(2, registry.RequirementCount);
    }
}
