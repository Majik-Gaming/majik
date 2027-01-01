using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tests.Multiplayer;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Combat;

/// <summary>
/// "Choose an opponent at random that this creature didn't attack during your last combat": the attacks a player declared
/// on players in their last finished combat phase (CR 506.1, 508.1b), kept across turns and extra combats, for the object
/// that attacked (CR 400.7). Real turns through the turn driver.
/// </summary>
public sealed class LastCombatTests
{
    /// <summary>The production filter, noting whom it allowed.</summary>
    private sealed record Spy(List<string> Allowed) : OpponentFilterDef
    {
        internal override bool Allows(EffectContext context, Player opponent)
        {
            var allowed = new ThisCreatureDidNotAttackInYourLastCombat().Allows(context, opponent);
            if (allowed) Allowed.Add(opponent.Name);
            return allowed;
        }
    }

    private sealed record Nothing : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context) => ValueTask.CompletedTask;
    }

    /// <summary>A table where Alice's creature notes, at each of its controller's combats, whom the filter allows, and
    /// attacks as the script says.</summary>
    private sealed class Scene : IDisposable
    {
        private readonly List<string> _allowed = [];

        /// <summary>Whom the filter has allowed since the last declaration of the live game.</summary>
        public List<string> Allowed => _allowed;

        public Scene(int seats, int seed = 1)
        {
            var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
            Table = new TestGame(deck, deck, seats >= 3 ? deck : null, dave: seats >= 4 ? deck : null, seed: seed);
            var definition = CardDefinition.Creature("Fixture Hellion", "", 2, 2);
            definition.WithAbility(new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.BeginningOfCombat),
                new EffectDef.ChooseRandomOpponent(new Nothing()) { Among = new Spy(_allowed), Otherwise = new Nothing() }));
            Definition = definition.Build();
            Creature = Hellion(Table.Alice);
            Table.Services.EventBus.Subscribe<StepStartedEvent>(step =>
            {
                // CR 603.3: the trigger has resolved by the time the declaration begins.
                if (step.StepType == StepStateType.DeclareAttackers)
                {
                    Combats.Add(string.Join(",", _allowed.Order()));
                    _allowed.Clear();
                }
                // CR 701.26b. A combat that did not tap this creature leaves it ready.
                if (step.StepType == StepStateType.EndOfCombat && Creature.Zone == ZoneType.Battlefield && Creature.IsTapped)
                    Creature.Untap();
            });
        }

        public TestGame Table { get; }

        private CardDefinition Definition { get; }

        public Creature Creature { get; set; }

        /// <summary>The opponents allowed in each combat, in the order of the combats.</summary>
        public List<string> Combats { get; } = [];

        public Creature Hellion(Player controller) =>
            Table.Place(controller, (Creature)DefinitionBuild.Build(Definition, controller));

        /// <summary>Alice's creature's next declarations: at whom, or at nothing.</summary>
        public void Attack(params object?[] targets)
        {
            foreach (var target in targets)
                Table.Script(Table.Alice).QueueAttackers(eligible => target is null
                    ? CombatPlan.None
                    : new CombatPlan([new AttackerDeclaration(Creature, target)]));
        }

        /// <summary>Plays Alice's turn <paramref name="turn"/> and whole turns up to <paramref name="last"/>.</summary>
        public Task Play(int turn, int last) => Table.PlayOnAsync(Table.Alice, turn, last);

        public void Concede(Player player)
        {
            _ = Table.Game.ConcedeWhenNextChecked(player);
            Table.CheckStateBasedActions();
        }

        public void Dispose() => Table.Dispose();
    }

    private static string All(params Player[] players) => string.Join(",", players.Select(p => p.Name).Order());

    [Fact]
    public async Task TheLastCombatIsKeptAcrossTurns()
    {
        using var scene = new Scene(2);
        var (a, b) = (scene.Table.Alice, scene.Table.Bob);
        // Turns 2, 4 and 6 are Alice's: attack Bob, nothing, nothing.
        scene.Attack(b, null, null);

        await scene.Play(2, 6);

        Assert.Equal([All(b), "", All(b)], scene.Combats.Where((_, at) => at % 2 == 0));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task OnlyThePlayerAttackedInTheLastCombatIsLeftOut(int seats)
    {
        using var scene = new Scene(seats);
        var table = scene.Table;
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        scene.Attack(b, c, null);

        await scene.Play(2, 2 + 2 * seats);

        var opponents = table.Players.Where(p => p != a).ToArray();
        var mine = scene.Combats.Where((_, at) => at % seats == 0).ToList();
        Assert.Equal([All(opponents), All([.. opponents.Where(p => p != b)]), All([.. opponents.Where(p => p != c)])], mine);
    }

    [Theory]
    [InlineData("nothing")]
    [InlineData("planeswalker")]
    [InlineData("battle")]
    public async Task AnAttackOnNoPlayerIsNoAttackOnAPlayer(string attacked)
    {
        using var scene = new Scene(3);
        var table = scene.Table;
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        object? target = null;
        if (attacked == "planeswalker") target = table.Enter(b, "Jace Beleren");
        if (attacked == "battle")
        {
            // CR 310.12a — Bob protects it.
            table.Script(a).QueueChoice(_ => [b]);
            target = await table.EnterAsync(a, "Invasion of Gobakhan // Lightshield Array");
            await table.ResolveAsync();
        }
        scene.Attack(b, target, null);

        await scene.Play(2, 8);

        Assert.Equal([All(b, c), All(c), All(b, c)], scene.Combats.Where((_, at) => at % 3 == 0));
    }

    [Theory]
    [InlineData("removed from combat")]
    [InlineData("stolen for a while")]
    public async Task ACreatureThatLeftCombatStillAttacked(string how)
    {
        using var scene = new Scene(3);
        var table = scene.Table;
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        AsBlockersAreDeclared(table, () =>
        {
            if (how == "removed from combat") scene.Creature.RemoveFromCombat();
            else scene.Creature.ChangeController(c);
            Assert.False(scene.Creature.IsAttacking());
        });
        scene.Attack(b, null);

        await scene.Play(2, 2);
        Assert.False(table.Game.AttackedInLastCombatOf(c, scene.Creature.Ref, b));
        scene.Creature.ChangeController(a);
        await scene.Play(5, 5);

        Assert.Equal(All(c), scene.Combats[^1]);
    }

    [Fact] // CR 508.4 — attacking, but it never attacked; and another creature's attack is not its own.
    public async Task ACreaturePutAttackingBesideAnAttackerDidNotAttack()
    {
        using var scene = new Scene(3);
        var table = scene.Table;
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var bear = (Creature)table.Place(a, "Grizzly Bears");
        AsBlockersAreDeclared(table, () =>
        {
            table.Game.Combat!.PutAttacking(scene.Creature, AttackTarget.Player(c));
            Assert.True(scene.Creature.IsAttacking());
        });
        table.Script(a).QueueAttackers(_ => new CombatPlan([new AttackerDeclaration(bear, b)]));
        scene.Attack(null, null);

        await scene.Play(2, 2);
        Assert.True(table.Game.AttackedInLastCombatOf(a, bear.Ref, b));
        await scene.Play(5, 5);

        Assert.Equal(All(b, c), scene.Combats[^1]);
    }

    [Fact]
    [ThreeSeatProof("Territorial Hellkite", 2, OpponentWordings.AnOpponent)]
    public async Task HellkiteAtThreeSeatsAttacksTheOpponentItDidNotAttackLastCombat()
    {
        var firsts = new HashSet<string>();
        for (var seed = 1; seed <= 16; seed++)
        {
            var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Mountain", 12)]);
            using var table = new TestGame(deck, deck, deck, seed: seed);
            var a = table.Alice;
            var hellkite = (Creature)table.Place(a, "Territorial Hellkite");
            table.SetAgent(a, new HeuristicBotAgent());
            var attacks = table.Record<CreatureAttacksEvent>();

            await table.PlayOnAsync(a, turn: 2, lastTurn: 5);

            var mine = attacks.Where(attack => attack.Attacker == hellkite)
                .Select(attack => (Player)attack.DefendingPlayerOrPlaneswalker).ToList();
            Assert.Equal(2, mine.Count);
            Assert.DoesNotContain(a, mine);
            Assert.NotSame(mine[0], mine[1]);
            firsts.Add(mine[0].Name);
        }

        Assert.Equal(2, firsts.Count);
    }

    private static void AsBlockersAreDeclared(TestGame table, Action happens)
    {
        var seen = 0;
        table.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.DeclareBlockers && ++seen == 1) happens();
        });
    }

    [Fact]
    public async Task AnExtraCombatReadsTheCombatBeforeItAndAnEmptyCombatEmptiesTheRecord()
    {
        using var scene = new Scene(3);
        var table = scene.Table;
        var (b, c) = (table.Bob, table.Carol);
        table.Services.Registries.AdditionalCombats.EnqueueAdditional();
        scene.Attack(b, null, null);

        await scene.Play(2, 5);

        // Turn 2 has two combats; turns 3 and 4 are Bob's and Carol's; turn 5 is Alice's.
        Assert.Equal([All(b, c), All(c), All(b, c)],
            [scene.Combats[0], scene.Combats[1], scene.Combats[^1]]);
    }

    [Fact]
    public async Task AfterTheAttackedPlayerLeftTheOtherOpponentIsAllowed()
    {
        using var scene = new Scene(3);
        var table = scene.Table;
        var (b, c) = (table.Bob, table.Carol);
        scene.Attack(b, null);
        await scene.Play(2, 2);
        scene.Concede(b);

        await scene.Play(5, 5);

        Assert.Equal(All(c), scene.Combats[^1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AControllerReadsTheirOwnLastCombat(bool ownerHasACombatWithoutIt)
    {
        using var scene = new Scene(3);
        var table = scene.Table;
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        scene.Attack(c);
        await scene.Play(2, 2);

        scene.Creature.ChangeController(b);
        await scene.Table.PlayOnAsync(b, turn: 3, lastTurn: 3);
        // Bob's combats never held it: Carol is allowed although it attacked them in Alice's.
        Assert.Equal(All(a, c), scene.Combats[^1]);

        if (ownerHasACombatWithoutIt)
        {
            await scene.Play(4, 4);
        }
        scene.Creature.ChangeController(a);
        await scene.Play(7, 7);

        Assert.Equal(ownerHasACombatWithoutIt ? All(b, c) : All(b), scene.Combats[^1]);
    }

    [Theory]
    [InlineData("the same")]
    [InlineData("blinked")]
    [InlineData("another of its name")]
    public async Task TheRecordIsOfTheObjectThatAttacked(string creature)
    {
        using var scene = new Scene(3);
        var table = scene.Table;
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        scene.Attack(b);
        await scene.Play(2, 2);

        if (creature == "blinked")
        {
            table.Services.Zones.MoveCardTo(scene.Creature, ZoneType.Exile);
            table.Services.Zones.MoveCardTo(scene.Creature, ZoneType.Battlefield);
        }
        else if (creature == "another of its name")
        {
            table.Services.Zones.MoveCardTo(scene.Creature, ZoneType.Exile);
            scene.Creature = scene.Hellion(a);
        }
        await scene.Play(5, 5);

        Assert.Equal(creature == "the same" ? All(c) : All(b, c), scene.Combats[^1]);
    }

    [Fact] // CR 400.7, 608.2h — the ability is still about the object it triggered from.
    public async Task AnAbilityWhoseSourceWasBlinkedReadsTheObjectItCameFrom()
    {
        using var scene = new Scene(3);
        var table = scene.Table;
        var (b, c) = (table.Bob, table.Carol);
        scene.Attack(b);
        await scene.Play(2, 2);
        var blinked = false;
        table.Services.EventBus.Subscribe<StackObjectAddedEvent>(_ =>
        {
            if (blinked) return;
            blinked = true;
            table.Services.Zones.MoveCardTo(scene.Creature, ZoneType.Exile);
            table.Services.Zones.MoveCardTo(scene.Creature, ZoneType.Battlefield);
        });

        await scene.Play(5, 5);

        Assert.True(blinked);
        Assert.Equal(All(c), scene.Combats[^1]);
    }

    [Fact]
    public async Task ASearchCopyHasTheRecordAndItsCombatsLeaveTheLiveOneAlone()
    {
        using var scene = new Scene(3);
        var table = scene.Table;
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        scene.Attack(b);
        await scene.Play(2, 2);

        var fork = SandboxGame.From(table.Players, new GameRandom(3), _ => new DeterministicBotAgent(),
            cardRepo: table.Services.Cards);
        await fork.ResumeAsync(PhaseStateType.Combat, fork.State.PlayerFor(a), turnNumber: 5, maxTurns: 5);
        // The copy's own combat read the record it was given.
        Assert.Equal([c.Name], scene.Allowed);
        scene.Allowed.Clear();
        await scene.Play(5, 5);

        Assert.Equal(All(c), scene.Combats[^1]);
    }

    // A copy goes on from the step it was made in, with the declaration made before it.
    [Theory]
    [InlineData(StepStateType.DeclareAttackers, false)]
    [InlineData(StepStateType.DeclareBlockers, true)]
    [InlineData(StepStateType.DeclareBlockers, false)]
    [InlineData(StepStateType.CombatDamage, false)]
    [InlineData(StepStateType.EndOfCombat, false)]
    public async Task ACopyMadeInACombatRecordsTheDeclarationItWasMadeAfter(StepStateType within, bool declaring)
    {
        using var scene = new Scene(3);
        var table = scene.Table;
        var (a, b) = (table.Alice, table.Bob);
        SandboxGame? fork = null;
        table.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            // The declare attackers step after its declaration is the game as the next step begins.
            if (step.StepType == (within == StepStateType.DeclareAttackers ? StepStateType.DeclareBlockers : within))
                fork ??= SandboxGame.From(table.Players, new GameRandom(3), _ => new DeterministicBotAgent(),
                    cardRepo: table.Services.Cards);
        });
        scene.Attack(b);
        await scene.Play(2, 2);

        var (copyA, copyB) = (fork!.State.PlayerFor(a), fork.State.PlayerFor(b));
        var creature = copyA.Zones.Battlefield.CardsView.OfType<Creature>().Single().Ref;
        Assert.False(fork.Game.AttackedInLastCombatOf(copyA, creature, copyB));
        await fork.ResumeAsync(PhaseStateType.Combat, copyA, turnNumber: 2, maxTurns: 2, within: within,
            declaring: declaring);

        Assert.True(fork.Game.AttackedInLastCombatOf(copyA, creature, copyB));
    }

    [Theory] // CR 508.8 — a copy resumed past a declaration in which nothing attacked.
    [InlineData(StepStateType.DeclareAttackers, false)]
    [InlineData(StepStateType.DeclareBlockers, true)]
    [InlineData(StepStateType.EndOfCombat, false)]
    public async Task ACopyResumedInACombatWithoutAttackersEmptiesItsRecordOnly(StepStateType within, bool declaring)
    {
        using var scene = new Scene(3);
        var table = scene.Table;
        var (a, b) = (table.Alice, table.Bob);
        scene.Attack(b);
        await scene.Play(2, 2);
        var creature = scene.Creature.Ref;

        var fork = SandboxGame.From(table.Players, new GameRandom(3), _ => new DeterministicBotAgent(),
            cardRepo: table.Services.Cards);
        var (copyA, copyB) = (fork.State.PlayerFor(a), fork.State.PlayerFor(b));
        Assert.True(fork.Game.AttackedInLastCombatOf(copyA, creature, copyB));
        await fork.ResumeAsync(PhaseStateType.Combat, copyA, turnNumber: 5, maxTurns: 5, within: within,
            declaring: declaring);

        Assert.False(fork.Game.AttackedInLastCombatOf(copyA, creature, copyB));
        Assert.True(table.Game.AttackedInLastCombatOf(a, creature, b));
    }
}
