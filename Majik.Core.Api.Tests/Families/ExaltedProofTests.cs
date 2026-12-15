using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5963 — the reader and the proof of the exalted line family (CR 702.83) in the six scenarios of line-shape proof design
/// 4.6. One partition: a count of instances, one printed by every card of the pool and two proved on a definition-built bearer.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ExaltedProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.exalted";
    private const string Squire = "Akrasan Squire"; // 1/1, Exalted
    private const string Dead = "Duty-Bound Dead"; // 0/2, Exalted and a regeneration ability
    private const string Memnite = "Memnite";

    private static ExaltedProof Proof() => new();

    private static WholeLineFamily Family => FamilyRegistry.Reader<ExaltedKeywordFamily>();

    private static CardEntity Card(string name) => EmbeddedCardRepository.Shared.GetByName(name)
        ?? throw new InvalidOperationException(name);

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in Proof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    // ── The reader ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(Squire, "Exalted", "1")]
    [InlineData(Squire, "Exalted (Whenever a creature you control attacks alone, that creature gets +1/+1 until end of turn.)", "1")]
    [InlineData(Squire, "Exalted, exalted", "2")]
    [InlineData(Squire, "Exalted, exalted, exalted", "3")]
    [InlineData("Angelic Benediction", "Exalted", "1")] // an enchantment
    [InlineData("Cathedral of War", "Exalted", "1")] // a land
    public void TheReader_TakesAWholeExaltedLineOfAPermanent(string card, string line, string parameters)
    {
        var reading = Family.Read(Card(card), line);
        reading!.Parameters.Should().Be(parameters);
        var printed = string.Join(", ", Enumerable.Repeat("exalted", int.Parse(parameters)).Skip(1).Prepend("Exalted"));
        Family.TryRender(reading).Should().Be(printed, "the reading prints the line without its reminder text (CR 207.2)");
    }

    [Theory]
    [InlineData(Squire, "exalted")] // not as printed
    [InlineData(Squire, "Exalted.")]
    [InlineData(Squire, "Exalted 2")]
    [InlineData(Squire, "Exalted, Exalted")]
    [InlineData(Squire, "Flying, exalted")] // another keyword beside it
    [InlineData(Squire, "Exalted, flying")]
    [InlineData(Squire, "Raid — Exalted")]
    [InlineData(Squire, "Other creatures you control have exalted.")]
    [InlineData(Squire, "Creatures you control with defender gain exalted until end of turn.")]
    [InlineData(Squire, "Pay {E}{E}: Put an exalted counter on target creature you control.")]
    [InlineData(Squire, "(Exalted)")]
    [InlineData(Squire, "")]
    [InlineData("Lightning Bolt", "Exalted")] // an instant
    [InlineData("Lava Spike", "Exalted")] // a sorcery
    [InlineData("Elusive Otter // Grove's Bounty", "Exalted")] // two faces
    public void TheReader_LeavesAnythingElse(string card, string line) => Family.Read(Card(card), line).Should().BeNull();

    [Theory]
    [InlineData("exalted", "0", null, null)]
    [InlineData("exalted", "01", null, null)]
    [InlineData("exalted", "-1", null, null)]
    [InlineData("exalted", "+1", null, null)]
    [InlineData("exalted", "one", null, null)]
    [InlineData("exalted", "", null, null)]
    [InlineData("exalted", "1", "~", null)]
    [InlineData("exalted", "1", null, "x")]
    [InlineData("prowess", "1", null, null)] // another family's reading
    public void AReadingItDoesNotCarry_PrintsAndDefinesNothing(string family, string parameters, string? self, string? rest)
    {
        var reading = new LineReading(family, parameters, self, rest);
        Family.TryRender(reading).Should().BeNull();
        Family.Define(reading).Should().BeNull();
    }

    // CR 113.2c — one ability for each printed instance.
    [Theory]
    [InlineData("1", 1)]
    [InlineData("2", 2)]
    public void AReading_DefinesOneKeywordForEachInstance(string parameters, int instances) =>
        Family.Define(new LineReading("exalted", parameters))!.Value
            .Should().Equal(Enumerable.Repeat<AbilityDef>(new AbilityDef.Keyword("Exalted"), instances));

    [Fact]
    public void ThePool_PrintsOneReadingOnThirtyFourCards()
    {
        Proof().PoolReadings.Select(r => r.Parameters).Should().Equal("1");
        ExaltedLinesInAGameTests.PrintingCards().Should().HaveCount(34);
        foreach (var (card, lines) in FamilyCards.PoolLines())
        foreach (var line in lines)
        {
            if (Family.Read(card, line.RecordText) is not { } reading) continue;
            LineText.Bare(line.RecordText).Should().Be(Family.TryRender(reading), $"{card.Name} prints it");
        }
    }

    // The keyword the family reads is run by a mechanism with its own real-game proof.
    [Fact]
    public void TheKeyword_HasItsMechanismProof() =>
        KeywordEnforcement.Rows[KeywordEnforcement.BinderTrigger].Should().Contain("Exalted");

    // ── The readings played ─────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public Task Baseline_EveryPrintedCount(string parameters) =>
        ProofRunner.For(Proof()).Baseline(new LineReading("exalted", parameters));

    // No card prints it twice on one line; a definition may, and each instance triggers (CR 113.2c, 603.2).
    [Fact]
    public Task Baseline_TwoInstancesOnOneBearer() => ProofRunner.For(Proof()).Baseline(new LineReading("exalted", "2"));

    [Fact]
    public void EveryReadingAndItsMutants_AreAudited()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == FamilyId).ToList();
        var mutants = family.Proof!.Cases.Sum(r => family.Proof!.Mutations(r).Count);
        var allocated = GC.GetTotalAllocatedBytes(precise: true);
        Benchmark.Within(TimeSpan.FromSeconds(30), () => Task.Run(async () =>
        {
            FamilyAudit.Cells([family], cells, FamilyRegistry.IsRealGame).Should().BeEmpty();
            (await FamilyAudit.Readings([family], cells)).Should().BeEmpty();
            (await FamilyAudit.Mutations([family])).Should().BeEmpty();
        }).GetAwaiter().GetResult(), elapsed => output.WriteLine(
            $"{family.Proof!.Cases.Count} readings and {mutants} mutants in {elapsed.TotalMilliseconds:F0} ms, "
            + $"{GC.GetTotalAllocatedBytes(precise: true) - allocated} allocated bytes"));
    }

    // ── The generated seatings ──────────────────────────────────────────

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange_EveryCard_ForAPlayerWhoDoesNotOwnIt() =>
        Proof().Sweep("", Variant.ControlChange, ExaltedLinesInAGameTests.Plays, output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats_EveryCard_ForTheThirdSeat() =>
        Proof().Sweep("", Variant.ThreeSeats, ExaltedLinesInAGameTests.Plays, output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy_EveryCard_AsATokenCopy() =>
        Proof().Sweep("", Variant.Copy, ExaltedLinesInAGameTests.Plays, output);

    // ── What the generated games cannot arrange ─────────────────────────

    // CR 113.7a, 608.2h — the source leaves with its trigger pending, and the trigger resolves by itself.
    [Theory]
    [InlineData(Squire)]
    [InlineData(Dead)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public async Task LastKnownInformation_ARemovedSourceStillPumpsTheAttacker(string name)
    {
        using var game = CombatGame();
        var source = (Permanent)game.Place(game.Alice, name);
        var attacker = (Creature)game.Place(game.Alice, Memnite);
        Attack(game, game.Alice, game.Bob, attacker);
        (int, int)? resolved = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Services.Stack.GetAll().Should().ContainSingle();
            ScenarioKit.Leave(game, source, ZoneType.Exile);
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            resolved = (attacker.Power, attacker.Toughness);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        source.Zone.Should().Be(ZoneType.Exile);
        resolved.Should().Be((2, 2));
        game.Bob.LifeTotal.Should().Be(18);
    }

    // CR 614.8, 701.19 — a regeneration shield replaces the destruction once: the pumped creature stays, out of combat.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task Replacement_ARegeneratedAttackerKeepsItsBonus_AndASecondDestructionKillsIt()
    {
        using var game = CombatGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var attacker = (Creature)game.Place(alice, Dead);
        var first = game.Place(bob, "Lightning Bolt", ZoneType.Hand);
        var second = game.Place(bob, "Lightning Bolt", ZoneType.Hand);
        var regenerate = attacker.Abilities.OfType<IActivatedAbility>().Single();
        var original = attacker.Ref;
        var fired = ExaltedProof.Firings(game, attacker);
        Attack(game, alice, bob, attacker);
        (int, int, bool, bool, ZoneType)? saved = null;
        game.Script(alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.AddMana(alice, "CCCB");
            return new PriorityAction.ActivateAbility(regenerate, []);
        });
        game.Script(bob).QueueTargets([attacker]);
        game.Script(bob).QueueTargets([attacker]);
        // Bob passes over the regeneration, bolts, passes over the bolt, and bolts again.
        game.Script(bob).QueuePriorityAt(StepStateType.DeclareBlockers, _ => PriorityAction.Pass);
        game.Script(bob).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.AddMana(bob, "R");
            return new PriorityAction.CastSpell(first, []);
        });
        game.Script(bob).QueuePriorityAt(StepStateType.DeclareBlockers, _ => PriorityAction.Pass);
        game.Script(bob).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            saved = (attacker.Power, attacker.Toughness, attacker.IsTapped, attacker.IsAttacking(), attacker.Zone);
            game.AddMana(bob, "R");
            return new PriorityAction.CastSpell(second, []);
        });

        await game.RunTurnAsync(alice);

        fired.Should().ContainSingle();
        saved.Should().Be((1, 3, true, false, ZoneType.Battlefield));
        attacker.Ref.Should().NotBe(original, "the first bolt used up the shield (CR 701.19a)");
        attacker.Zone.Should().Be(ZoneType.Graveyard);
        bob.LifeTotal.Should().Be(20);
    }

    // CR 707.2 — a token copy triggers for its own controller's lone attacker, the original for its own; a copy of
    // a pumped creature has its printed power and toughness.
    [Fact]
    public async Task ACopyAndItsOriginal_EachWatchTheirOwnController()
    {
        using var game = CombatGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var original = (Permanent)game.Place(alice, Squire);
        Permanent copy;
        using (game.Game.EnterScope()) copy = TokenFactory.CreateCopies(original, bob, 1, game.Services.Zones).Single();
        var alicesAttacker = (Creature)game.Place(alice, Memnite);
        var bobsAttacker = (Creature)game.Place(bob, Memnite);
        var originals = ExaltedProof.Firings(game, original);
        var copies = ExaltedProof.Firings(game, copy);
        Attack(game, alice, bob, alicesAttacker);
        Attack(game, bob, alice, bobsAttacker);
        Permanent? copyOfPumped = null;
        game.Script(alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            alicesAttacker.Power.Should().Be(2);
            using (game.Game.EnterScope())
                copyOfPumped = TokenFactory.CreateCopies(alicesAttacker, alice, 1, game.Services.Zones).Single();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(alice, turn: 2);
        originals.Should().ContainSingle();
        copies.Should().BeEmpty();
        ((Creature)copyOfPumped!).Power.Should().Be(1, "a copy takes the printed values (CR 707.2)");
        await game.RunTurnAsync(bob, turn: 3);

        originals.Should().ContainSingle();
        copies.Should().ContainSingle();
    }

    // CR 613.1f — a creature that has lost all its abilities (Dress Down) has no exalted to trigger.
    [Theory]
    [InlineData(Squire)]
    [InlineData("Sublime Archangel")] // its own instance, and the one it grants
    public async Task ACreatureThatLostItsAbilities_DoesNotTrigger(string sourceName)
    {
        using var game = CombatGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.Place(alice, sourceName);
        var attacker = (Creature)game.Place(alice, Memnite);
        game.Place(bob, "Dress Down");
        var fired = AllFirings(game);
        Attack(game, alice, bob, attacker);

        await game.RunTurnAsync(alice);

        fired.Should().BeEmpty();
        bob.LifeTotal.Should().Be(19);
    }

    // CR 613.1f, 611.3b — a granted instance ends with the permanent that grants it.
    [Fact]
    public async Task AGrantedInstance_EndsWithThePermanentThatGrantsIt()
    {
        using var game = CombatGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var source = (Permanent)game.Place(alice, "Sublime Archangel");
        var attacker = (Creature)game.Place(alice, Memnite);
        var murder = game.Place(bob, "Murder", ZoneType.Hand);
        var fired = AllFirings(game);
        Attack(game, alice, bob, attacker);
        game.Script(bob).QueueTargets([source]);
        game.Script(bob).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            game.AddMana(bob, "BBB");
            return new PriorityAction.CastSpell(murder, []);
        });

        await game.RunTurnAsync(alice);

        source.Zone.Should().Be(ZoneType.Graveyard);
        fired.Should().BeEmpty();
        bob.LifeTotal.Should().Be(19);
    }

    private static List<TriggeredAbility> AllFirings(TestGame game)
    {
        var fired = new List<TriggeredAbility>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is TriggeredAbility { KeywordName: "Exalted" } trigger) fired.Add(trigger);
        });
        return fired;
    }

    private static TestGame CombatGame() =>
        new(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library));

    private static void Attack(TestGame game, Player attacker, Player defender, Permanent creature) =>
        game.Script(attacker).QueueAttackers(new CombatPlan([new AttackerDeclaration(creature, defender)]));
}
