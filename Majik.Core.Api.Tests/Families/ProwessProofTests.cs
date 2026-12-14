using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5924 — the proof of the prowess line family (CR 702.108) in the six scenarios of line-shape proof design 4.6, for a
/// list with one prowess and a list with more, each with a card of the pool: Jeskai Student (read from its text) and
/// Thor Odinson (a generated definition that prints two).
/// </summary>
[Trait("Category", "Guard")]
public sealed class ProwessProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.prowess";
    private const string Single = ProwessKeywordFamily.Single;
    private const string Multiple = ProwessKeywordFamily.Multiple;
    private const string Student = "Jeskai Student"; // 1/3, Prowess
    private const string Thor = "Thor Odinson"; // 4/4, Flying, vigilance, prowess, prowess
    private const string Swiftspear = "Monastery Swiftspear"; // 1/2, Haste, prowess
    private const string Bauble = "Mishra's Bauble";

    private static ProwessProof Proof() => new();

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in Proof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    // ── The readings ────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(Readings))]
    [ExpectsContainedFault]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Single)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Multiple)]
    public Task Baseline_EveryPrintedList(string parameters) =>
        ProofRunner.For(Proof()).Baseline(new LineReading("prowess", parameters));

    [Fact]
    public void ThePool_PrintsSevenListsTheFamilyReads()
    {
        Proof().PoolReadings.Select(r => r.Parameters).Should().BeEquivalentTo(
        [
            "prowess", "prowess;prowess", "prowess;haste", "flying;prowess", "menace;prowess", "vigilance;prowess",
            "flying;vigilance;prowess;prowess",
        ]);
    }

    // The definition form against the printed words themselves, not against the reader (line-shape proof design 4.10).
    [Fact]
    public void EveryLineTheFamilyReads_DefinesItsPrintedKeywordsInOrder()
    {
        var family = FamilyRegistry.Reader<ProwessKeywordFamily>();
        var lines = 0;
        foreach (var (card, printed) in FamilyCards.PoolLines())
        foreach (var line in printed)
        {
            if (family.Read(card, line.RecordText) is not { } reading) continue;
            lines++;
            family.Define(reading)!.Value.Cast<AbilityDef.Keyword>().Select(k => k.Name.ToLowerInvariant())
                .Should().Equal(LineText.Bare(line.RecordText).ToLowerInvariant().Split(", "), $"{card.Name} prints them");
        }
        lines.Should().BeGreaterThan(80, "the pool prints the list on many cards");
        output.WriteLine($"{lines} lines read");
    }

    [Fact]
    [ExpectsContainedFault]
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

    [Theory]
    [InlineData(Single)]
    [InlineData(Multiple)]
    [ExpectsContainedFault]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Single)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Multiple)]
    public Task ControlChange_EveryCard_ForAPlayerWhoDoesNotOwnIt(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, ProwessLinesInAGameTests.Plays, output);

    [Theory]
    [InlineData(Single)]
    [InlineData(Multiple)]
    [ExpectsContainedFault]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Single)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Multiple)]
    public Task ThreeSeats_EveryCard_ForTheThirdSeat(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, ProwessLinesInAGameTests.Plays, output);

    [Theory]
    [InlineData(Single)]
    [InlineData(Multiple)]
    [ExpectsContainedFault]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Single)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Multiple)]
    public Task Copy_EveryCard_AsATokenCopy(string partition) =>
        Proof().Sweep(partition, Variant.Copy, ProwessLinesInAGameTests.Plays, output);

    // ── What the generated games cannot arrange ─────────────────────────

    // CR 113.7a, 400.7, 608.2h — a trigger on the stack pumps the object it came from and no successor.
    [Theory]
    [InlineData(Student, 1)]
    [InlineData(Thor, 2)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Single)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Multiple)]
    public async Task LastKnownInformation_ABlinkedSourceGetsNothingFromItsEarlierTriggers(string name, int instances)
    {
        using var game = new TestGame();
        var card = (Creature)game.Place(game.Alice, name);
        var printed = (card.Power, card.Toughness);
        var bauble = game.Place(game.Alice, Bauble, ZoneType.Hand);
        var second = game.Place(game.Alice, Bauble, ZoneType.Hand);
        var shift = game.Place(game.Alice, "Cloudshift", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "W");
        var first = card.Ref;
        (await game.CastAsync(game.Alice, bauble)).Should().BeTrue();
        ProwessProof.OnStack(game, card).Should().Be(instances);
        // Cloudshift is a noncreature spell: its own triggers resolve first, for the object that then leaves.
        (await game.CastAsync(game.Alice, shift, card)).Should().BeTrue();
        await game.ResolveAsync();

        card.Ref.Should().NotBe(first, "it returned as a new object (CR 400.7)");
        (card.Power, card.Toughness).Should().Be(printed, "no earlier bonus reaches the new object");

        (await game.CastAsync(game.Alice, second)).Should().BeTrue();
        await game.ResolveAsync();
        (card.Power, card.Toughness).Should().Be((printed.Power + instances, printed.Toughness + instances));
    }

    // CR 113.7a — without its source the trigger still resolves, and pumps nothing.
    [Theory]
    [InlineData(Student, 1)]
    [InlineData(Thor, 2)]
    public async Task LastKnownInformation_ARemovedSourceLeavesNoBonusBehind(string name, int instances)
    {
        using var game = new TestGame();
        var card = (Creature)game.Place(game.Alice, name);
        var printed = (card.Power, card.Toughness);
        var bauble = game.Place(game.Alice, Bauble, ZoneType.Hand);
        game.SetTurn(game.Alice);
        var effects = game.Services.Effects.EffectCount;
        (await game.CastAsync(game.Alice, bauble)).Should().BeTrue();
        ProwessProof.OnStack(game, card).Should().Be(instances);
        ScenarioKit.Leave(game, card, ZoneType.Exile);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile);
        (card.Power, card.Toughness).Should().Be(printed);
        game.Services.Stack.GetAll().Should().BeEmpty();
        game.Services.Effects.EffectCount.Should().Be(effects);
    }

    // CR 614, 616.1 — two replacements change where the spell goes, the controller picking one: the spell was cast once.
    [Theory]
    [InlineData(Student, 1)]
    [InlineData(Thor, 2)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Single)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Multiple)]
    public async Task Replacement_ASpellExiledInsteadOfBuried_PumpsOnceForEachInstance(string name, int instances)
    {
        using var scene = new Scene();
        var game = scene.Game;
        var card = (Creature)game.Place(game.Alice, name);
        var printed = (card.Power, card.Toughness);
        game.Place(game.Alice, ScenarioKit.GraveyardReplacement);
        game.Place(game.Bob, "Leyline of the Void");
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        var spike = game.Place(game.Alice, "Lava Spike", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "RR");
        var fired = Firings(game, card);

        (await game.CastAsync(game.Alice, shock, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        shock.Zone.Should().Be(ZoneType.Exile, "the replacement changed where it went (CR 614.1a)");
        fired.Should().HaveCount(instances);
        (card.Power, card.Toughness).Should().Be((printed.Power + instances, printed.Toughness + instances));
        card.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0, "the bonus is no counter (CR 613.4c)");

        (await game.CastAsync(game.Alice, spike, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();
        fired.Should().HaveCount(2 * instances);
        (card.Power, card.Toughness).Should().Be((printed.Power + 2 * instances, printed.Toughness + 2 * instances));
    }

    // CR 601.2i, 603.2, 702.108a — only its controller's noncreature spells, each once it has been cast.
    [Theory]
    [InlineData(Student, 1)]
    [InlineData(Thor, 2)]
    public async Task OnlyItsControllersCastNoncreatureSpellsTrigger_EvenWhenTheSpellIsCountered(string name, int instances)
    {
        using var game = new TestGame(carol: new());
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        var card = (Creature)game.Place(alice, name);
        var (power, toughness) = (card.Power, card.Toughness);
        var shock = game.Place(alice, "Shock", ZoneType.Hand);
        var spike = game.Place(alice, "Lava Spike", ZoneType.Hand);
        var bauble = game.Place(alice, Bauble, ZoneType.Hand);
        var memnite = game.Place(alice, "Memnite", ZoneType.Hand);
        var unpaid = game.Place(alice, "Lightning Bolt", ZoneType.Hand);
        var mountain = game.Place(alice, "Mountain", ZoneType.Hand);
        var counter = game.Place(bob, "Counterspell", ZoneType.Hand);
        var bobs = game.Place(bob, "Shock", ZoneType.Hand);
        var carols = game.Place(carol, "Shock", ZoneType.Hand);
        game.SetTurn(alice);
        var fired = Firings(game, card);
        void Seen(int casts)
        {
            fired.Should().HaveCount(casts * instances);
            (card.Power, card.Toughness).Should().Be((power + casts * instances, toughness + casts * instances));
        }

        // An instant, countered under its triggers: they resolve first and keep their bonus.
        game.AddMana(alice, "R");
        (await game.CastAsync(alice, shock, bob)).Should().BeTrue();
        ProwessProof.OnStack(game, card).Should().Be(instances, "each instance has its own trigger above the spell");
        (card.Power, card.Toughness).Should().Be((power, toughness));
        var spell = game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single();
        game.AddMana(bob, "UU");
        (await game.CastAsync(bob, counter, spell)).Should().BeTrue();
        await game.ResolveAsync();
        bob.LifeTotal.Should().Be(20, "the Shock was countered");
        Seen(1);

        // A sorcery, and an artifact.
        game.AddMana(alice, "R");
        (await game.CastAsync(alice, spike, bob)).Should().BeTrue();
        await game.ResolveAsync();
        Seen(2);
        (await game.CastAsync(alice, bauble)).Should().BeTrue();
        await game.ResolveAsync();
        Seen(3);

        // A creature spell, a cast the game refuses, a land play and an activated ability.
        (await game.CastAsync(alice, memnite)).Should().BeTrue();
        await game.ResolveAsync();
        (await game.CastAsync(alice, unpaid, bob)).Should().BeFalse("no mana pays for it");
        (await game.ActAsync(alice, new PriorityAction.PlayLand(mountain))).Should().BeTrue();
        var draw = ((Permanent)bauble).Abilities.OfType<Majik.Core.Abilities.IActivatedAbility>().Single();
        (await game.ActivateAsync(alice, draw, alice)).Should().BeTrue();
        await game.ResolveAsync();
        Seen(3);

        // Either opponent's spell.
        game.AddMana(bob, "R");
        game.AddMana(carol, "R");
        (await game.CastAsync(bob, bobs, alice)).Should().BeTrue();
        await game.ResolveAsync();
        (await game.CastAsync(carol, carols, alice)).Should().BeTrue();
        await game.ResolveAsync();
        Seen(3);
    }

    // CR 109.5, 603.3a, 611.2c — a trigger keeps its controller and pumps the same permanent after control moves.
    [Theory]
    [InlineData(Student, 1)]
    [InlineData(Thor, 2)]
    public async Task APendingTriggerKeepsItsController_AndOnlyTheNewControllersCastsTrigger(string name, int instances)
    {
        using var game = new TestGame(carol: new());
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        var card = (Creature)game.Place(alice, name);
        var (power, toughness) = (card.Power, card.Toughness);
        var carolsBauble = game.Place(carol, Bauble, ZoneType.Hand);
        var carolsShock = game.Place(carol, "Shock", ZoneType.Hand);
        var bobsShock = game.Place(bob, "Shock", ZoneType.Hand);
        game.SetTurn(carol);
        Take(game, card, carol);
        var fired = Firings(game, card);

        (await game.CastAsync(carol, carolsBauble)).Should().BeTrue();
        ProwessProof.OnStack(game, card).Should().Be(instances);
        fired.Should().OnlyContain(t => ReferenceEquals(t.Controller, carol));
        Take(game, card, bob);
        await game.ResolveAsync();
        (card.Power, card.Toughness).Should().Be((power + instances, toughness + instances));

        game.AddMana(carol, "R");
        (await game.CastAsync(carol, carolsShock, alice)).Should().BeTrue();
        await game.ResolveAsync();
        fired.Should().HaveCount(instances, "Carol no longer controls it");
        game.AddMana(bob, "R");
        (await game.CastAsync(bob, bobsShock, alice)).Should().BeTrue();
        await game.ResolveAsync();
        fired.Should().HaveCount(2 * instances).And.Subject.Skip(instances).Should().OnlyContain(t => ReferenceEquals(t.Controller, bob));
        (card.Power, card.Toughness).Should().Be((power + 2 * instances, toughness + 2 * instances));
    }

    // CR 800.4a — a leaving player takes their waiting triggers and the effect that gave them the creature.
    [Theory]
    [InlineData(Student, 1)]
    [InlineData(Thor, 2)]
    public async Task TheControllersConcessionRemovesTheWaitingTriggers_AndPumpsNothing(string name, int instances)
    {
        using var game = new TestGame(carol: new());
        var (alice, carol) = (game.Alice, game.Carol);
        var card = (Creature)game.Place(alice, name);
        var printed = (card.Power, card.Toughness);
        var bauble = game.Place(carol, Bauble, ZoneType.Hand);
        game.SetTurn(carol);
        Take(game, card, carol);
        (await game.CastAsync(carol, bauble)).Should().BeTrue();
        ProwessProof.OnStack(game, card).Should().Be(instances);
        Task? concession = null;
        game.Script(carol).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            concession = game.Game.ConcedeWhenNextChecked(carol);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();
        await Assert.IsAssignableFrom<Task>(concession).WaitAsync(HangGuard.Bound);

        game.Services.Stack.GetAll().Should().BeEmpty();
        card.Controller.Should().BeSameAs(alice);
        card.Zone.Should().Be(ZoneType.Battlefield);
        (card.Power, card.Toughness).Should().Be(printed, "no trigger is reassigned (CR 800.4a)");
    }

    // CR 603.2c, 603.10a, 400.7 — two bearers leave together: no returnee gets an earlier bonus, and arriving triggers nothing.
    [Fact]
    public async Task TwoBearersBlinkedTogether_GetNothingFromTheirEarlierTriggers()
    {
        using var game = new TestGame();
        var student = (Creature)game.Place(game.Alice, Student);
        var thor = (Creature)game.Place(game.Alice, Thor);
        var bauble = game.Place(game.Alice, Bauble, ZoneType.Hand);
        var flicker = game.Place(game.Alice, "Ghostly Flicker", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2U");
        var refs = (student.Ref, thor.Ref);
        var studentFired = Firings(game, student);
        var thorFired = Firings(game, thor);

        (await game.CastAsync(game.Alice, bauble)).Should().BeTrue();
        ProwessProof.OnStack(game, student).Should().Be(1);
        game.Script(game.Alice).QueueTargets([student, thor]);
        (await game.CastAsync(game.Alice, flicker)).Should().BeTrue();
        await game.ResolveAsync();

        student.Ref.Should().NotBe(refs.Item1);
        thor.Ref.Should().NotBe(refs.Item2);
        (student.Power, student.Toughness).Should().Be((1, 3));
        (thor.Power, thor.Toughness).Should().Be((4, 4));
        studentFired.Should().HaveCount(2, "the Bauble and the Flicker, and nothing for arriving");
        thorFired.Should().HaveCount(4);
    }

    // CR 514.2, 611.2a, 613.4c — the bonuses last through the end step, and end together with the damage in cleanup.
    [Theory]
    [InlineData(Swiftspear, 1, 1)]
    [InlineData(Thor, 2, 2)]
    public async Task TheBonusAndTheMarkedDamageEndTogetherInCleanup(string name, int instances, int shocks)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library));
        var (alice, bob) = (game.Alice, game.Bob);
        var card = (Creature)game.Place(alice, name);
        var (power, toughness) = (card.Power, card.Toughness);
        var bauble = game.Place(alice, Bauble, ZoneType.Hand);
        game.SetTurn(alice);
        (await game.CastAsync(alice, bauble)).Should().BeTrue();
        await game.ResolveAsync();
        for (var i = 0; i < shocks; i++)
        {
            var shock = game.Place(bob, "Shock", ZoneType.Hand);
            game.AddMana(bob, "R");
            (await game.CastAsync(bob, shock, card)).Should().BeTrue();
            await game.ResolveAsync();
        }
        Take(game, card, bob);
        (card.Damage >= toughness).Should().BeTrue("the damage would destroy it at its printed toughness");
        (int, int, int)? atEnd = null;
        game.Script(alice).QueuePriorityAt(StepStateType.End, _ =>
        {
            atEnd = (card.Power, card.Toughness, card.Damage);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(alice);

        atEnd.Should().Be((power + instances, toughness + instances, 2 * shocks));
        card.Zone.Should().Be(ZoneType.Battlefield, "damage and bonus leave in the same action (CR 514.2)");
        (card.Power, card.Toughness, card.Damage).Should().Be((power, toughness, 0));
        card.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    // CR 707.12 — a copy of a card that is cast is a spell cast; CR 707.10 — the spell copy it puts nowhere else is none.
    [Theory]
    [InlineData(Student, 1)]
    [InlineData(Thor, 2)]
    public async Task ACastCopyOfACardTriggers(string name, int instances)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library));
        var alice = game.Alice;
        var card = (Creature)game.Place(alice, name);
        var (power, toughness) = (card.Power, card.Toughness);
        var lich = (Creature)game.Place(alice, "Demilich");
        lich.ClearSummoningSickness();
        var shock = game.Place(alice, "Shock", ZoneType.Graveyard);
        game.SetTurn(alice);
        game.Place(alice, "Mountain"); // the copy is paid for as any spell, during the attack trigger
        var fired = Firings(game, card);
        game.Script(alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(lich, game.Bob)]));
        game.Script(alice).QueueTargets([shock]);
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueTargets([game.Bob]);
        (int, int)? atBlockers = null;
        game.Script(alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            atBlockers = (card.Power, card.Toughness);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(alice);

        game.Bob.LifeTotal.Should().BeLessThan(20 - 4, "the Demilich and the cast copy both dealt damage");
        fired.Should().HaveCount(instances, "the copy is cast, once");
        atBlockers.Should().Be((power + instances, toughness + instances));
    }

    private static void Take(TestGame game, Permanent card, Player controller)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Effects.Register(ControlEffects.Gain(card, controller));
    }

    private static List<TriggeredAbility> Firings(TestGame game, ICard source)
    {
        var fired = new List<TriggeredAbility>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is TriggeredAbility { KeywordName: "Prowess" } trigger && ReferenceEquals(trigger.Source, source))
                fired.Add(trigger);
        });
        return fired;
    }
}
