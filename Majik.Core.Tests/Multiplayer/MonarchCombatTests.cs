using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>CR 724.2. The combat-damage transfer in a running game.</summary>
public sealed class MonarchCombatTests
{
    [Fact]
    public async Task SimultaneousHitsWaitAsTwoIndependentFiringsUnderTheDamagedMonarch()
    {
        using var table = CrownedTable();
        var first = Attacker(table);
        var second = Attacker(table);
        var changes = table.Record<MonarchChangedEvent>();
        var resolved = new List<Player?>();
        var pending = new List<(ITriggeredAbility Ability, Permanent Source, Player? Monarch, int Pending, int Stacked)>();
        table.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.TriggeringEvent is not CombatDamageDealtEvent hit) return;
            pending.Add((e.Ability, hit.Source, table.Game.Monarch, table.Services.Triggers.PendingCount,
                table.Services.Stack.GetAll().Count));
            if (pending.Count == 2)
                table.Script(table.Bob).QueueTriggerOrder([pending[1].Ability, pending[0].Ability]);
        });
        table.Script(table.Alice).QueuePriorityAt(StepStateType.CombatDamage, ctx =>
        {
            Assert.Equal(2, pending.Count);
            Assert.Same(table.Bob, table.Game.Monarch);
            Assert.Same(pending[0].Ability, ctx.Stack.Top);
            Assert.Equal(2, ctx.Stack.GetAll().Count);
            return PriorityAction.Pass;
        });
        table.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (pending.Any(hit => ReferenceEquals(hit.Ability, e.StackObject)))
                resolved.Add(table.Game.Monarch);
        });

        await AttackAsync(table, new(first, table.Bob), new(second, table.Bob));

        Assert.Equal(new[] { 1, 2 }, pending.Select(hit => hit.Pending));
        Assert.NotSame(pending[0].Ability, pending[1].Ability);
        Assert.NotSame(pending[0].Source, pending[1].Source);
        foreach (var hit in pending)
        {
            var firing = Assert.IsType<TriggeredAbility>(hit.Ability);
            Assert.Same(table.Bob, hit.Monarch);
            Assert.Same(table.Bob, firing.Controller);
            Assert.Same(hit.Source, firing.TriggeringObject?.Card);
            Assert.Equal(hit.Source.Ref, firing.TriggeringObject?.Object);
            Assert.IsType<string>(firing.Source);
            Assert.Null(firing.SourceObject);
            Assert.Empty(firing.TargetRequests);
            Assert.Equal(0, hit.Stacked);
        }
        Assert.Equal(new[] { table.Alice, table.Alice }, resolved);
        var transfer = Assert.Single(changes);
        Assert.Same(table.Bob, transfer.PreviousMonarch);
        Assert.Same(table.Alice, transfer.NewMonarch);
    }

    [Theory]
    [InlineData("redirect to monarch", 2)]
    [InlineData("redirect away", 0)]
    [InlineData("prevent all", 0)]
    [InlineData("prevent one", 1)]
    [InlineData("noncombat", 0)]
    [InlineData("planeswalker", 0)]
    [InlineData("no monarch", 0)]
    public async Task OnlyPositiveCombatDamageToTheCurrentHolderTriggers(string kind, int expectedAmount)
    {
        using var table = CrownedTable(crown: kind != "no monarch");
        var source = Attacker(table);
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();
        object defender = table.Bob;
        switch (kind)
        {
            case "redirect to monarch":
                defender = table.Carol;
                ReplaceDamage(table, source, intent => intent with { TargetPlayer = table.Bob });
                break;
            case "redirect away":
                ReplaceDamage(table, source, intent => intent with { TargetPlayer = table.Carol });
                break;
            case "prevent all":
                table.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(2));
                break;
            case "prevent one":
                table.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));
                break;
            case "noncombat":
                using (table.Game.EnterScope())
                    Assert.Equal(2, DamageFunnel.Deal(table.Bob, 2, source));
                await table.ResolveAsync();
                break;
            case "planeswalker":
                defender = table.Place(table.Bob, new Planeswalker("Defender", "1", startingLoyalty: 4));
                break;
        }
        if (kind != "noncombat") await AttackAsync(table, new AttackerDeclaration(source, defender));

        if (expectedAmount > 0)
        {
            var hit = Assert.IsType<CombatDamageDealtEvent>(CombatFiring(firings).TriggeringEvent);
            Assert.Same(table.Bob, hit.TargetPlayer);
            Assert.Equal(expectedAmount, hit.Amount);
            Assert.Same(table.Alice, table.Game.Monarch);
        }
        else
        {
            Assert.Empty(firings);
            Assert.Same(kind == "no monarch" ? null : table.Bob, table.Game.Monarch);
            if (kind == "no monarch") table.Game.BecomeMonarch(table.Bob);
            var control = Attacker(table);
            table.Script(table.Alice).QueueAttackers(new CombatPlan([new(control, table.Bob)]));
            await table.RunTurnAsync(table.Alice, turn: 3);
            Assert.Same(control, Assert.IsType<CombatDamageDealtEvent>(CombatFiring(firings).TriggeringEvent).Source);
            Assert.Same(table.Alice, table.Game.Monarch);
        }
        Assert.Empty(table.Services.Stack.GetAll());
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(16, false)]
    [InlineData(16, true)]
    [InlineData(128, false)]
    [InlineData(128, true)]
    public async Task ACombatDamageBatchQueuesExactlyOneFiringPerUnpreventedHit(int attackers, bool prevent)
    {
        using var table = new TestGame(alice: new(Deck: ["Mountain", "Mountain"]), bob: new(Life: 1_000), carol: new());
        table.Game.BecomeMonarch(table.Bob);
        var attack = Enumerable.Range(0, attackers)
            .Select(_ => new AttackerDeclaration(Attacker(table), table.Bob)).ToArray();
        var absorbed = prevent ? attackers : 0;
        if (prevent) table.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(absorbed));
        var peakPending = 0;
        table.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.TriggeringEvent is CombatDamageDealtEvent)
                peakPending = table.Services.Triggers.PendingCount;
        });
        var hits = table.Record<CombatDamageDealtEvent>();

        await AttackAsync(table, attack);

        Assert.Equal(1_000 - 2 * attackers + absorbed, table.Bob.LifeTotal);
        Assert.Equal(attackers - absorbed / 2, hits.Count);
        Assert.Equal(hits.Count, peakPending);
        Assert.Same(table.Alice, table.Game.Monarch);
    }

    [Fact]
    public async Task AnAnimatedNoncreatureCardCanDealTheTriggeringDamage()
    {
        using var table = CrownedTable();
        var land = (Permanent)table.Place(table.Alice, "Mountain");
        using (table.Game.EnterScope())
            TypeEffects.RegisterLandAnimation(table.Services.Effects, land, null, 2, 2, grantsHaste: true);
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();

        await AttackAsync(table, new AttackerDeclaration(land, table.Bob));

        Assert.Same(land, Assert.IsType<CombatDamageDealtEvent>(CombatFiring(firings).TriggeringEvent).Source);
        Assert.Same(table.Alice, table.Game.Monarch);
    }

    [Fact]
    public async Task LethalDamageRemovesTheDepartingMonarchsPendingFiringsBeforeStacking()
    {
        using var table = CrownedTable();
        var lethal = table.Place(table.Alice, new Creature("Lethal attacker", "1", 20, 2));
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();
        var stacked = table.Record<StackObjectAddedEvent>();
        var changes = table.Record<MonarchChangedEvent>();

        await AttackAsync(table, new AttackerDeclaration(lethal, table.Bob));

        var lostFiring = CombatFiring(firings).Ability;
        Assert.Same(table.Bob, lostFiring.Controller);
        Assert.True(table.Bob.HasLost);
        Assert.Equal(0, table.Services.Triggers.PendingCount);
        Assert.DoesNotContain(stacked, e => ReferenceEquals(e.StackObject, lostFiring));
        Assert.Same(table.Alice, Assert.Single(changes).NewMonarch);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResolvingUsesCurrentControllerEvenAfterAnotherPlayerTakesTheCrown(bool barred)
    {
        using var table = CrownedTable(fourthSeat: true);
        var source = Attacker(table);
        var next = table.Carol;
        var otherHolder = table.Players[3];
        var responses = 0;
        table.Script(table.Alice).QueuePriorityAt(StepStateType.CombatDamage, ctx =>
        {
            Assert.Single(ctx.Stack.GetAll());
            table.Services.Effects.Register(ControlEffects.Gain(source, next));
            Assert.Same(next, source.Controller);
            table.Game.BecomeMonarch(otherHolder);
            if (barred) table.Game.PreventBecomingMonarchThisTurn(next);
            responses++;
            return PriorityAction.Pass;
        });

        await AttackAsync(table, new AttackerDeclaration(source, table.Bob));

        Assert.Equal(1, responses);
        Assert.Same(barred ? otherHolder : next, table.Game.Monarch);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task BulkDeathAndReturnUseTheOriginalObjectsLastController(bool controllerLeaves, bool forkAfterReturn)
    {
        using var table = CrownedTable();
        var source = Attacker(table);
        var otherCreature = Attacker(table);
        var original = source.Ref;
        SandboxGame? fork = null;
        var response = new Instant("Response", "0");
        table.Script(table.Alice).QueuePriorityAt(StepStateType.CombatDamage, ctx =>
        {
            var firing = Assert.IsType<TriggeredAbility>(Assert.Single(ctx.Stack.GetAll()));
            Assert.Equal(original, firing.TriggeringObject?.Object);
            table.PushSpell(table.Alice, response, new Effect("Destroy and return", async resolution =>
            {
                table.Services.Effects.Register(ControlEffects.Gain(source, table.Carol));
                await Fx.MoveToGraveyardAsync([source, otherCreature], resolution);
                Assert.Equal(ZoneType.Graveyard, otherCreature.Zone);
                await Fx.ReturnFromGraveyardToBattlefieldAsync(source, table.Alice, resolution, table.Services.Zones);
                Assert.Same(table.Alice, source.Controller);
                Assert.Null(table.Game.TryGet(original));
                Assert.Same(table.Carol, table.Game.LastKnown(original)?.Controller);
                if (controllerLeaves) _ = table.Game.ConcedeWhenNextChecked(table.Carol);
            }));
            return PriorityAction.Pass;
        });
        table.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (forkAfterReturn && e.StackObject is Majik.Core.Spells.ISpell spell && spell.Card == response)
                fork = Fork(table, explicitStack: true);
        });

        await AttackAsync(table, new AttackerDeclaration(source, table.Bob));

        Assert.NotEqual(original, source.Ref);
        Assert.Equal(controllerLeaves, table.Carol.HasLost);
        Assert.Same(controllerLeaves ? table.Bob : table.Carol, table.Game.Monarch);
        if (!forkAfterReturn) return;
        Assert.NotNull(fork);
        Assert.Null(fork.Game.TryGet(original));
        Assert.Same(fork.State.PlayerFor(table.Carol), fork.Game.LastKnown(original)?.Controller);
        await ResolveInFork(table, fork);
        Assert.Same(fork.State.PlayerFor(table.Carol), fork.Game.Monarch);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ACopyKeepsAFiringAndResolvesItForItsOwnController(bool onStack, bool explicitStack)
    {
        using var table = CrownedTable();
        var source = Attacker(table);
        SandboxGame? fork = null;
        string? before = null;
        void Capture()
        {
            before = Fingerprint(table.Game);
            fork = Fork(table, explicitStack);
            table.Game.PreventBecomingMonarchThisTurn(table.Alice);
        }

        if (onStack)
            table.Script(table.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
            {
                Capture();
                return PriorityAction.Pass;
            });
        else
            table.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
            {
                if (e.TriggeringEvent is CombatDamageDealtEvent) Capture();
            });

        await AttackAsync(table, new AttackerDeclaration(source, table.Bob));

        Assert.NotNull(fork);
        Assert.Equal(before, Fingerprint(fork.Game));
        Assert.Equal(2, fork.Game.Services.Triggers.RegisteredCount);
        Assert.Equal(onStack ? 0 : 1, fork.Game.Services.Triggers.PendingCount);
        Assert.Equal(onStack ? 1 : 0, fork.Game.Services.Stack.GetAll().Count);
        Assert.Same(fork.State.PlayerFor(table.Bob), fork.Game.Monarch);
        await ResolveInFork(table, fork);
        Assert.Same(fork.State.PlayerFor(table.Alice), fork.Game.Monarch);
        Assert.Same(table.Bob, table.Game.Monarch);
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#4535")]
    public async Task FirstStrikeCanTransferTheCrownBeforeOrdinaryDamage()
    {
        using var table = CrownedTable();
        var first = Attacker(table);
        first.AddAbility(new KeywordAbility("First strike", first, table.Alice));
        var regular = Attacker(table);
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();
        Player? holderDuringOrdinaryDamage = null;
        table.Services.EventBus.Subscribe<CombatDamageDealtEvent>(hit =>
        {
            if (hit.Source == regular) holderDuringOrdinaryDamage = table.Game.Monarch;
        });

        await AttackAsync(table, new(first, table.Bob), new(regular, table.Bob));

        Assert.Same(table.Alice, holderDuringOrdinaryDamage);
        Assert.Equal(first.Ref, Assert.IsType<TriggeredAbility>(CombatFiring(firings).Ability).TriggeringObject!.Object);
    }

    private static TestGame CrownedTable(bool crown = true, bool fourthSeat = false)
    {
        string[] library = ["Mountain", "Island", "Plains"];
        var table = new TestGame(alice: new(Deck: library), bob: new(Deck: library),
            carol: new(Deck: library), dave: fourthSeat ? new(Deck: library) : null);
        if (crown) table.Game.BecomeMonarch(table.Bob);
        return table;
    }

    private static Creature Attacker(TestGame table) =>
        table.Place(table.Alice, new Creature("Attacker", "1", 2, 2));

    private static TriggeredAbilityTriggeredEvent CombatFiring(IEnumerable<TriggeredAbilityTriggeredEvent> firings) =>
        Assert.Single(firings, e => e.TriggeringEvent is CombatDamageDealtEvent);

    private static async Task AttackAsync(TestGame table, params AttackerDeclaration[] attackers)
    {
        table.Script(table.Alice).QueueAttackers(new CombatPlan(attackers));
        await table.RunTurnAsync(table.Alice);
    }

    private static void ReplaceDamage(TestGame table, Permanent source, Func<DamageIntent, DamageIntent?> replace) =>
        table.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => intent.IsCombatDamage && intent.Source == source, (intent, _) => replace(intent)));

    private static SandboxGame Fork(TestGame table, bool explicitStack) =>
        SandboxGame.From(table.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            liveStack: explicitStack ? table.Services.Stack : null);

    private static async Task ResolveInFork(TestGame table, SandboxGame fork)
    {
        using var scope = fork.Driver.Open();
        fork.Driver.SetPosition(fork.State.PlayerFor(table.Alice), 2, StepStateType.CombatDamage);
        await fork.Driver.PriorityRoundAsync();
        Assert.Equal(0, fork.Game.Services.Triggers.PendingCount);
        Assert.Empty(fork.Game.Services.Stack.GetAll());
    }

    private static string Fingerprint(Majik.Core.Game.Game game) =>
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount)
        + $"/monarch:{game.Monarch?.Name}";
}
