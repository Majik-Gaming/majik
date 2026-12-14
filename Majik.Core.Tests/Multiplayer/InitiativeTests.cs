using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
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

/// <summary>CR 725.1-5. The initiative in a running game.</summary>
public sealed class InitiativeTests
{
    private const string Source = "The initiative";

    [Fact]
    public async Task TwoCreaturesHittingTheHolderFireOneTakeoverUnderTheHolder()
    {
        using var table = Table();
        var first = Attacker(table);
        var second = Attacker(table);
        var takes = table.Record<InitiativeTakenEvent>();
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();
        var responses = 0;
        table.Script(table.Alice).QueuePriorityAt(StepStateType.CombatDamage, ctx =>
        {
            // CR 725.2 — nothing changes until the one firing resolves.
            var firing = Assert.IsType<TriggeredAbility>(Assert.Single(ctx.Stack.GetAll()));
            Assert.Same(table.Bob, table.Game.Initiative);
            Assert.Same(table.Bob, firing.Controller);
            Assert.Same(table.Alice, firing.TriggeringPlayer);
            Assert.Equal(Source, firing.Source);
            Assert.Null(firing.SourceObject);
            Assert.Empty(firing.TargetRequests);
            Assert.Empty(takes);
            responses++;
            return PriorityAction.Pass;
        });

        await AttackAsync(table, new(first, table.Bob), new(second, table.Bob));

        Assert.Equal(1, responses);
        Assert.IsType<CreaturesHitPlayer>(Takeover(firings).TriggeringEvent);
        Assert.Same(table.Alice, table.Game.Initiative);
        var take = Assert.Single(takes);
        Assert.Same(table.Bob, take.Previous);
        Assert.Same(table.Alice, take.Taker);
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#4535")]
    public async Task FirstStrikeTakesTheInitiativeBeforeOrdinaryDamage()
    {
        using var table = Table();
        var first = Attacker(table);
        first.AddAbility(new KeywordAbility("First strike", first, table.Alice));
        var regular = Attacker(table);
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();
        var takes = table.Record<InitiativeTakenEvent>();
        Player? holderDuringOrdinaryDamage = null;
        table.Services.EventBus.Subscribe<CombatDamageDealtEvent>(hit =>
        {
            if (hit.Source == regular) holderDuringOrdinaryDamage = table.Game.Initiative;
        });

        await AttackAsync(table, new(first, table.Bob), new(regular, table.Bob));

        // CR 510.4, 725.2 — the second damage step hits a player who no longer holds it.
        Assert.Same(table.Alice, holderDuringOrdinaryDamage);
        Takeover(firings);
        Assert.Single(takes);
    }

    [Fact]
    public async Task AHitOnAnotherPlayerInTheSameDamageStepAddsNoFiring()
    {
        using var table = Table();
        var atHolder = Attacker(table);
        var atCarol = Attacker(table);
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();

        await AttackAsync(table, new(atHolder, table.Bob), new(atCarol, table.Carol));

        var hit = Assert.IsType<CreaturesHitPlayer>(Takeover(firings).TriggeringEvent);
        Assert.Same(table.Bob, hit.Damaged);
        Assert.Same(table.Alice, table.Game.Initiative);
    }

    [Theory]
    [InlineData("redirect to holder", 1)]
    [InlineData("redirect away", 0)]
    [InlineData("prevent all", 0)]
    [InlineData("prevent one", 1)]
    [InlineData("noncombat", 0)]
    [InlineData("planeswalker", 0)]
    [InlineData("no holder", 0)]
    public async Task OnlyCombatDamageActuallyDealtToTheHolderFires(string kind, int expectedFirings)
    {
        using var table = Table(bobHolds: kind != "no holder");
        var source = Attacker(table);
        var attack = new List<AttackerDeclaration>();
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();
        object defender = table.Bob;
        switch (kind)
        {
            case "redirect to holder":
                defender = table.Carol;
                Redirect(table, source, intent => intent with { TargetPlayer = table.Bob });
                break;
            case "redirect away":
                Redirect(table, source, intent => intent with { TargetPlayer = table.Carol });
                break;
            case "prevent all":
                table.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(2));
                break;
            case "prevent one":
                attack.Add(new(Attacker(table), table.Bob));
                table.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(2));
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
        attack.Insert(0, new(source, defender));
        if (kind != "noncombat") await AttackAsync(table, [.. attack]);

        Assert.Equal(expectedFirings, firings.Count(IsTakeover));
        if (expectedFirings > 0)
        {
            Assert.Same(table.Alice, table.Game.Initiative);
            return;
        }
        Assert.Same(kind == "no holder" ? null : table.Bob, table.Game.Initiative);

        // The control: an unhindered hit on the holder does fire.
        if (kind == "no holder") Assert.True(table.Game.TakeInitiative(table.Bob));
        var control = Attacker(table);
        table.Script(table.Alice).QueueAttackers(new CombatPlan([new(control, table.Bob)]));
        await table.RunTurnAsync(table.Alice, turn: 5);
        Takeover(firings);
        Assert.Same(table.Alice, table.Game.Initiative);
    }

    [Fact]
    public async Task CreaturesOfTwoControllersHittingTheHolderFireOnceForEach()
    {
        using var table = Table(bobHolds: false);
        Assert.True(table.Game.TakeInitiative(table.Carol));
        var unblocked = Attacker(table);
        var blocked = Attacker(table);
        var blocker = table.Place(table.Bob, new Creature("Blocker", "1", 1, 5));
        // CR 615.8, 725.2 — Bob's blocker deals its combat damage to Carol instead.
        Redirect(table, blocker, intent => intent with { TargetCreature = null, TargetPlayer = table.Carol });
        table.Script(table.Bob).QueueBlockers(new BlockPlan([new(blocker, blocked)]));
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();
        var takes = table.Record<InitiativeTakenEvent>();

        await AttackAsync(table, new(unblocked, table.Carol), new(blocked, table.Bob));

        var fired = firings.Where(IsTakeover).ToList();
        Assert.Equal(2, fired.Count);
        Assert.All(fired, f => Assert.Same(table.Carol, f.Ability.Controller));
        Assert.Equal(new[] { table.Alice.Name, table.Bob.Name },
            fired.Select(f => ((TriggeredAbility)f.Ability).TriggeringPlayer!.Name).Order());
        Assert.Equal(2, takes.Count);
        Assert.Same(table.Carol, takes[0].Previous);
        Assert.Same(takes[0].Taker, takes[1].Previous);
        Assert.Same(takes[1].Taker, table.Game.Initiative);
        Assert.NotSame(takes[0].Taker, takes[1].Taker);
    }

    [Fact]
    public async Task TheControllerOfTheCreatureTakesItNotItsOwner()
    {
        using var table = Table();
        var borrowed = table.Place(table.Carol, new Creature("Borrowed", "1", 2, 2));
        using (table.Game.EnterScope())
            table.Services.Effects.Register(ControlEffects.Gain(borrowed, table.Alice));

        await AttackAsync(table, new AttackerDeclaration(borrowed, table.Bob));

        Assert.Same(table.Carol, borrowed.Owner);
        Assert.Same(table.Alice, table.Game.Initiative);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task TheRecipientIsFixedWhenItTriggers(bool changeControl, bool destroy)
    {
        using var table = Table();
        var source = Attacker(table);
        var responses = 0;
        table.Script(table.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            table.PushSpell(table.Alice, new Instant("Response", "0"), new Effect("Respond", async resolution =>
            {
                if (changeControl) table.Services.Effects.Register(ControlEffects.Gain(source, table.Carol));
                if (destroy) await Fx.MoveToGraveyardAsync([source], resolution);
            }));
            responses++;
            return PriorityAction.Pass;
        });

        await AttackAsync(table, new AttackerDeclaration(source, table.Bob));

        Assert.Equal(1, responses);
        if (destroy) Assert.Equal(ZoneType.Graveyard, source.Zone);
        else Assert.Same(table.Carol, source.Controller);
        Assert.Same(table.Alice, table.Game.Initiative);
    }

    [Fact]
    public async Task ATakingPlayerWhoHasLeftDoesNotTakeIt()
    {
        using var table = Table();
        var takes = table.Record<InitiativeTakenEvent>();
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();
        table.Script(table.Alice).QueuePriorityAt(StepStateType.CombatDamage, ctx =>
        {
            _ = table.Game.ConcedeWhenNextChecked(table.Alice);
            return PriorityAction.Pass;
        });

        await AttackAsync(table, new AttackerDeclaration(Attacker(table), table.Bob));

        Takeover(firings);
        Assert.True(table.Alice.HasLost);
        Assert.Same(table.Bob, table.Game.Initiative);
        Assert.Empty(takes);
        Assert.Empty(table.Services.Stack.GetAll());
    }

    [Fact]
    public async Task AHolderKilledByTheDamagePassesItAndTheirWaitingTakeoverIsRemoved()
    {
        using var table = Table();
        var lethal = table.Place(table.Alice, new Creature("Lethal attacker", "1", 20, 2));
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();
        var stacked = table.Record<StackObjectAddedEvent>();
        var takes = table.Record<InitiativeTakenEvent>();

        await AttackAsync(table, new AttackerDeclaration(lethal, table.Bob));

        var lost = Takeover(firings).Ability;
        Assert.Same(table.Bob, lost.Controller);
        Assert.True(table.Bob.HasLost);
        Assert.DoesNotContain(stacked, e => ReferenceEquals(e.StackObject, lost));
        Assert.Equal(0, table.Services.Triggers.PendingCount);
        var take = Assert.Single(takes);
        Assert.Same(table.Bob, take.Previous);
        Assert.Same(table.Alice, take.Taker);
    }

    [Fact]
    public async Task ACopyOfTheTakeoverIsARetake()
    {
        using var table = Table();
        var takes = table.Record<InitiativeTakenEvent>();
        var copies = 0;
        table.Script(table.Alice).QueuePriorityAt(StepStateType.CombatDamage, ctx =>
        {
            // CR 707.10 — the copy keeps the firing's "that player".
            var firing = Assert.IsType<TriggeredAbility>(Assert.Single(ctx.Stack.GetAll()));
            using (table.Game.EnterScope()) table.Services.Stack.Push(firing.NewFiring());
            copies++;
            return PriorityAction.Pass;
        });

        await AttackAsync(table, new AttackerDeclaration(Attacker(table), table.Bob));

        Assert.Equal(1, copies);
        Assert.Equal(new (Player?, Player)[] { (table.Bob, table.Alice), (table.Alice, table.Alice) },
            takes.Select(e => (e.Previous, e.Taker)));
        Assert.Same(table.Alice, table.Game.Initiative);
    }

    [Fact]
    public async Task TakingItAgainIsAnnouncedAndKeepsOneListener()
    {
        using var table = Table(bobHolds: false);
        var triggers = table.Services.Triggers;
        var baseline = triggers.RegisteredCount;
        var takes = table.Record<InitiativeTakenEvent>();

        Assert.Null(table.Game.Initiative);
        Assert.True(table.Game.TakeInitiative(table.Alice));
        Assert.True(table.Game.TakeInitiative(table.Alice));

        // CR 725.5 — a second "takes", not a second designation.
        Assert.Equal(new (Player?, Player)[] { (null, table.Alice), (table.Alice, table.Alice) },
            takes.Select(e => (e.Previous, e.Taker)));
        Assert.Same(table.Alice, table.Game.Initiative);
        Assert.Equal(baseline + 3, triggers.RegisteredCount);

        var attacker = table.Place(table.Bob, new Creature("Bob attacker", "1", 2, 2));
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();
        table.Script(table.Bob).QueueAttackers(new CombatPlan([new(attacker, table.Alice)]));
        await table.RunTurnAsync(table.Bob);

        Takeover(firings);
        Assert.Same(table.Bob, table.Game.Initiative);
        Assert.Equal(baseline + 3, triggers.RegisteredCount);
    }

    [Theory]
    [InlineData("another player's turn", 0, "Bob")]
    [InlineData("their own turn", 1, "Alice")]
    [InlineData("no active player", 2, "Bob")]
    public void WhenTheHolderLeavesItPassesAtOnce(string when, int expected, string holderName)
    {
        using var table = new TestGame(carol: new(), dave: new());
        table.SetTurn(table.Alice);
        var game = table.Game;
        var leaving = holderName == "Alice" ? table.Alice : table.Bob;
        Assert.True(game.TakeInitiative(leaving));
        // CR 800.4j — the turn goes on with no active player.
        if (when == "no active player") game.Leave(table.Alice, LeaveReason.Conceded);
        var announced = new List<string>();
        table.Services.EventBus.Subscribe<InitiativeTakenEvent>(e => announced.Add($"{e.Previous!.Name}>{e.Taker.Name}"));
        table.Services.EventBus.Subscribe<PlayerLostEvent>(e => announced.Add($"lost {e.Player.Name}"));

        game.Leave(leaving, LeaveReason.Conceded);

        // CR 725.4 — the active player; else the next in turn order.
        var successor = new[] { table.Alice, table.Bob, table.Carol }[expected];
        Assert.Same(successor, game.Initiative);
        Assert.Equal(new[] { $"{leaving.Name}>{successor.Name}", $"lost {leaving.Name}" }, announced);
        Assert.False(game.TakeInitiative(leaving));
    }

    [Fact]
    public void PlayersWhoLoseTogetherAreAllSkipped()
    {
        using var table = new TestGame(carol: new(), dave: new(), erin: new());
        table.SetTurn(table.Alice);
        var game = table.Game;
        Assert.True(game.TakeInitiative(table.Bob));
        var takes = table.Record<InitiativeTakenEvent>();
        table.Alice.PoisonCounters = 10;
        table.Bob.PoisonCounters = 10;

        Assert.True(table.CheckStateBasedActions());

        Assert.Same(table.Carol, game.Initiative);
        var take = Assert.Single(takes);
        Assert.Same(table.Bob, take.Previous);
        Assert.Same(table.Carol, take.Taker);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheEndOfTheGameDoesNotPassIt(bool draw)
    {
        using var table = new TestGame();
        table.SetTurn(table.Alice);
        var game = table.Game;
        Assert.True(game.TakeInitiative(table.Bob));
        var takes = table.Record<InitiativeTakenEvent>();
        // Bob's venture for taking it (CR 725.2) still waits.
        var waiting = table.Services.Triggers.PendingCount;

        if (draw) game.Leave(table.Players, LeaveReason.Draw);
        else game.Leave(table.Bob, LeaveReason.Conceded);

        // CR 104.1 — the game is over; nobody takes anything.
        Assert.False(game.TakeInitiative(table.Alice));
        Assert.Empty(takes);
        Assert.Equal(waiting, table.Services.Triggers.PendingCount);
        using var other = new TestGame();
        Assert.False(game.TakeInitiative(other.Bob));
        Assert.Null(other.Game.Initiative);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OneSeatHoldingBothDesignationsPassesBoth(bool activeBarredFromMonarch)
    {
        using var table = new TestGame(carol: new());
        table.SetTurn(table.Alice);
        var game = table.Game;
        Assert.True(game.BecomeMonarch(table.Bob));
        Assert.True(game.TakeInitiative(table.Bob));
        if (activeBarredFromMonarch) game.PreventBecomingMonarchThisTurn(table.Alice);
        var order = new List<string>();
        table.Services.EventBus.Subscribe<MonarchChangedEvent>(e => order.Add($"monarch {e.NewMonarch!.Name}"));
        table.Services.EventBus.Subscribe<InitiativeTakenEvent>(e => order.Add($"initiative {e.Taker.Name}"));

        game.Leave(table.Bob, LeaveReason.Conceded);

        var monarch = activeBarredFromMonarch ? table.Carol : table.Alice;
        Assert.Same(monarch, game.Monarch);
        Assert.Same(table.Alice, game.Initiative);
        Assert.Equal(new[] { $"monarch {monarch.Name}", $"initiative {table.Alice.Name}" }, order);
    }

    [Fact]
    public async Task OneHolderOfBothOrdersTheMonarchAndTakeoverFirings()
    {
        using var table = Table();
        Assert.True(table.Game.BecomeMonarch(table.Bob));
        var first = Attacker(table);
        var second = Attacker(table);
        var stacked = 0;
        table.Script(table.Alice).QueuePriorityAt(StepStateType.CombatDamage, ctx =>
        {
            Assert.All(ctx.Stack.GetAll(), o => Assert.Same(table.Bob, o.Controller));
            stacked = ctx.Stack.GetAll().Count;
            return PriorityAction.Pass;
        });

        await AttackAsync(table, new(first, table.Bob), new(second, table.Bob));

        Assert.Equal(3, stacked);
        Assert.Same(table.Alice, table.Game.Monarch);
        Assert.Same(table.Alice, table.Game.Initiative);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ACopyKeepsATakeoverAndResolvesItForItsOwnPlayers(bool onStack, bool explicitStack)
    {
        using var table = Table();
        SandboxGame? fork = null;
        string? before = null;
        void Capture()
        {
            before = Fingerprint(table.Game);
            fork = Fork(table, explicitStack);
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
                if (e.TriggeringEvent is CreaturesHitPlayer) Capture();
            });

        await AttackAsync(table, new AttackerDeclaration(Attacker(table), table.Bob));

        Assert.NotNull(fork);
        Assert.Contains($"{table.Bob.Name} (initiative)", before);
        Assert.Equal(before, Fingerprint(fork.Game));
        Assert.Equal(3, fork.Game.Services.Triggers.RegisteredCount);
        Assert.Equal(onStack ? 0 : 1, fork.Game.Services.Triggers.PendingCount);
        Assert.Equal(onStack ? 1 : 0, fork.Game.Services.Stack.GetAll().Count);
        Assert.Same(fork.State.PlayerFor(table.Bob), fork.Game.Initiative);
        // The original resolved its own firing already; take it back to tell the two apart.
        Assert.True(table.Game.TakeInitiative(table.Carol));

        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(fork.State.PlayerFor(table.Alice), 2, StepStateType.CombatDamage);
            await fork.Driver.PriorityRoundAsync();
        }

        Assert.Same(fork.State.PlayerFor(table.Alice), fork.Game.Initiative);
        Assert.Same(table.Carol, table.Game.Initiative);
    }

    [Fact]
    public void ACopyKeepsTheDepartedTurnSeatForSuccession()
    {
        using var table = new TestGame(carol: new(), dave: new());
        var game = table.Game;
        table.SetTurn(table.Alice);
        Assert.True(game.TakeInitiative(table.Carol));
        game.Leave(table.Alice, LeaveReason.Conceded);

        var fork = SandboxGame.From(table.Players, new GameRandom(1), _ => new ScriptedAgent());
        using (fork.Game.EnterScope()) fork.Game.Leave(fork.State.PlayerFor(table.Carol), LeaveReason.Conceded);

        // CR 725.4, 800.4j — from Alice's seat, not from Carol's.
        Assert.Same(fork.State.PlayerFor(table.Bob), fork.Game.Initiative);
        Assert.Same(table.Carol, game.Initiative);
    }

    private static TestGame Table(bool bobHolds = true)
    {
        string[] library = ["Mountain", "Island", "Plains", "Swamp", "Forest"];
        var table = new TestGame(alice: new(Deck: library), bob: new(Deck: library), carol: new(Deck: library));
        // These tests are of the designation and the takeover: with no dungeon to enter, the
        // ventures of CR 725.2 do nothing. UndercityTests prove them.
        foreach (var player in table.Players) player.Venture.SetOutsideTheGame([]);
        if (bobHolds) Assert.True(table.Game.TakeInitiative(table.Bob));
        return table;
    }

    private static Creature Attacker(TestGame table) =>
        table.Place(table.Alice, new Creature("Attacker", "1", 2, 2));

    private static TriggeredAbilityTriggeredEvent Takeover(IEnumerable<TriggeredAbilityTriggeredEvent> firings) =>
        Assert.Single(firings, IsTakeover);

    private static bool IsTakeover(TriggeredAbilityTriggeredEvent e) =>
        InitiativeTriggers.KindOf(e.Ability) == InitiativeTriggers.TakeoverKind;

    private static async Task AttackAsync(TestGame table, params AttackerDeclaration[] attackers)
    {
        table.Script(table.Alice).QueueAttackers(new CombatPlan(attackers));
        await table.RunTurnAsync(table.Alice);
    }

    private static void Redirect(TestGame table, Permanent source, Func<DamageIntent, DamageIntent?> replace) =>
        table.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => intent.IsCombatDamage && intent.Source == source, (intent, _) => replace(intent)));

    private static SandboxGame Fork(TestGame table, bool explicitStack) =>
        SandboxGame.From(table.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            liveStack: explicitStack ? table.Services.Stack : null);

    private static string Fingerprint(Majik.Core.Game.Game game) =>
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
}
