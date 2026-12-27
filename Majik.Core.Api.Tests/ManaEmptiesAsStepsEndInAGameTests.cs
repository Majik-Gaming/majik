using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Mana;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using static Majik.Core.StateMachine.StepStateType;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #4497 — CR 500.5, 106.4: unused mana empties from each pool as each step and
/// phase ends. Mana an effect says is not lost stays for as long as it says.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ManaEmptiesAsStepsEndInAGameTests
{
    // ---- plain mana ------------------------------------------------------

    [Fact]
    public async Task ManaFloatedInUpkeep_IsGoneInTheMainPhase_AndCannotBeSpent()
    {
        var t = Table(hand: ["Lightning Bolt"], battlefield: ["Mountain"]);
        var mountain = t.In(t.Alice, ZoneType.Battlefield, "Mountain");
        var bolt = t.In(t.Alice, ZoneType.Hand, "Lightning Bolt");
        var boltOfferedInMain = false;

        var seen = await Play(t, p =>
        {
            if (t.Facade.CurrentPhase == PreCombatMain && p.LegalActions!.CastableCardIds.Contains(bolt.InstanceId))
                boltOfferedInMain = true;
        }, At(Upkeep, () => new ActivateManaAbilityCommand(mountain.InstanceId, "R")));

        seen.Pool(Upkeep).Should().Contain(1, "the mana is in the pool during the step it was made in");
        seen.Pool(PreCombatMain).Should().OnlyContain(n => n == 0, "CR 500.5 — it emptied as the upkeep ended");
        boltOfferedInMain.Should().BeFalse("the only mana source is tapped and its mana is gone");
        t.Problems.Should().BeEmpty();
    }

    [Theory]
    [InlineData(PreCombatMain, BeginningOfCombat)]
    [InlineData(BeginningOfCombat, DeclareAttackers)]
    [InlineData(DeclareAttackers, DeclareBlockers)]
    [InlineData(DeclareBlockers, CombatDamage)]
    [InlineData(CombatDamage, PostCombatMain)]
    [InlineData(PostCombatMain, End)]
    public async Task ManaFloatedInAStepOrPhase_IsGoneInTheNextOne(StepStateType floatIn, StepStateType next)
    {
        var t = Table(battlefield: ["Mountain", "Grizzly Bears"]);
        var mountain = t.In(t.Alice, ZoneType.Battlefield, "Mountain");
        t.Attack.Add(t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId);

        var seen = await Play(t, null, At(floatIn, () => new ActivateManaAbilityCommand(mountain.InstanceId, "R")));

        seen.Pool(floatIn).Should().Contain(1);
        seen.Pool(next).Should().NotBeEmpty("the game reaches that step").And.OnlyContain(n => n == 0);
        t.Problems.Should().BeEmpty();
    }

    [Theory]
    [InlineData(Upkeep, PreCombatMain)]
    [InlineData(PreCombatMain, BeginningOfCombat)]
    [InlineData(DeclareAttackers, DeclareBlockers)]
    public async Task ATypeGivenManaAbilityUsesTheSameStepDuration(StepStateType floatIn, StepStateType next)
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Wooded Foothills", "Grizzly Bears"]),
            new Seat(Battlefield: ["Blood Moon"]));
        var fetch = t.In(t.Alice, ZoneType.Battlefield, "Wooded Foothills");
        t.Attack.Add(t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId);

        var seen = await Play(t, null, At(floatIn, () => new ActivateManaAbilityCommand(fetch.InstanceId, "R")));

        seen.Pool(floatIn).Should().Contain(1);
        seen.Pool(next).Should().NotBeEmpty().And.OnlyContain(n => n == 0);
        t.Problems.Should().BeEmpty();
    }

    [Fact]
    public async Task ARitualCastInUpkeep_ManaIsGoneByTheMainPhase()
    {
        var t = Table(hand: ["Pyretic Ritual"], battlefield: ["Mountain", "Mountain"]);
        var ritual = t.In(t.Alice, ZoneType.Hand, "Pyretic Ritual");

        var seen = await Play(t, null, At(Upkeep, () => LiveTable.Cast(ritual)));

        seen.Pool(Upkeep).Should().Contain(3);
        seen.Pool(PreCombatMain).Should().OnlyContain(n => n == 0);
        t.Problems.Should().BeEmpty();
    }

    [Fact]
    public async Task ManaWithASpendRestriction_EmptiesToo()
    {
        var t = Table(battlefield: ["Ancient Ziggurat"]);
        var ziggurat = t.In(t.Alice, ZoneType.Battlefield, "Ancient Ziggurat");
        var trackedInMain = -1;

        var seen = await Play(t, _ =>
        {
            if (t.Facade.CurrentPhase == PreCombatMain) trackedInMain = t.Alice.ManaPool.Units.Count(u => u.Restriction is not null);
        }, At(Upkeep, () => new ActivateManaAbilityCommand(ziggurat.InstanceId, "G")));

        seen.Pool(Upkeep).Should().Contain(1);
        seen.Pool(PreCombatMain).Should().OnlyContain(n => n == 0);
        trackedInMain.Should().Be(0, "the restricted unit emptied");
        t.Problems.Should().BeEmpty();
    }

    [Fact]
    public async Task EachCombatPhaseEndsItsOwnSteps_AndAnAdditionalCombatStartsWithAnEmptyPool()
    {
        // Delirium: Fear of Missing Out grants an additional combat phase.
        var t = LiveTable.Create(
            new Seat(
                Battlefield: ["Fear of Missing Out", "Mountain"],
                Graveyard: ["Memnite", "Lightning Bolt", "Mountain", "Divination"]),
            new Seat());
        var fear = t.In(t.Alice, ZoneType.Battlefield, "Fear of Missing Out");
        var mountain = t.In(t.Alice, ZoneType.Battlefield, "Mountain");
        t.Attack.Add(fear.InstanceId);
        t.DeclineTargets = true; // untap nothing: no attackers in the extra combat
        var steps = new List<StepStateType>();
        t.Facade.EventBus.Subscribe<StepStartedEvent>(e => steps.Add(e.StepType));

        var seen = await Play(t, null, At(CombatDamage, () => new ActivateManaAbilityCommand(mountain.InstanceId, "R")));

        steps.SkipWhile(s => s != BeginningOfCombat).TakeWhile(s => s != PostCombatMain).Should().Equal(
            BeginningOfCombat, DeclareAttackers, DeclareBlockers, CombatDamage, EndOfCombat,
            BeginningOfCombat, DeclareAttackers, EndOfCombat);
        seen.Pool(CombatDamage).Should().Contain(1);
        seen.Pool(BeginningOfCombat).Should().OnlyContain(n => n == 0);
        t.Problems.Should().BeEmpty();
    }

    // ---- mana that is not lost -------------------------------------------

    [Fact]
    public async Task KarnsMana_StaysThroughTheTurn_AndIsGoneNextTurn_WhilePlainManaEmpties()
    {
        var t = Table(battlefield: ["Karn, Legacy Reforged", "Memnite", "Mountain"]);
        var mountain = t.In(t.Alice, ZoneType.Battlefield, "Mountain");

        var seen = await Play(t, null, maxTurns: 2,
            At(PreCombatMain, () => new ActivateManaAbilityCommand(mountain.InstanceId, "R")));

        seen.Pool(PreCombatMain).Should().Contain(3, "Karn's two and the Mountain's one");
        seen.Pool(PostCombatMain).Should().OnlyContain(n => n == 2);
        seen.Pool(End).Should().NotBeEmpty().And.OnlyContain(n => n == 2);
        seen.PoolOnBobsTurn.Should().NotBeEmpty().And.OnlyContain(n => n == 0, "CR 514.2 — until end of turn");
        t.Problems.Should().BeEmpty();
    }

    [Fact]
    public async Task BirgisMana_StaysThroughTheTurn_AndPlainManaOfTheSameColourIsSpentFirst()
    {
        var t = Table(
            hand: ["Memnite", "Lightning Bolt"],
            battlefield: ["Birgi, God of Storytelling", "Mountain"]);
        var mountain = t.In(t.Alice, ZoneType.Battlefield, "Mountain");
        var memnite = t.In(t.Alice, ZoneType.Hand, "Memnite");
        var bolt = t.In(t.Alice, ZoneType.Hand, "Lightning Bolt");

        var seen = await Play(t, null, maxTurns: 2,
            At(PreCombatMain,
                () => LiveTable.Cast(memnite),                                      // +{R}, kept
                () => new ActivateManaAbilityCommand(mountain.InstanceId, "R"),     // +{R}, plain
                () => LiveTable.Cast(bolt)));                                       // pays {R}, +{R}, kept

        seen.Pool(End).Should().NotBeEmpty().And.OnlyContain(n => n == 2,
            "the Mountain's mana paid for the Bolt, so both of Birgi's stay");
        seen.PoolOnBobsTurn.Should().OnlyContain(n => n == 0);
        t.Problems.Should().BeEmpty();
    }

    [Fact]
    public async Task FirebendingMana_LastsThroughCombat_AndIsGoneAfterIt()
    {
        var t = Table();
        var roku = AvatarRokuFactory.Create(t.Alice, t.Facade.Zones, t.Facade.Triggers);
        t.PlaceBuilt(t.Alice, roku);
        t.Attack.Add(roku.InstanceId);

        var seen = await Play(t, null);

        seen.Pool(DeclareAttackers).Should().Contain(4);
        seen.Pool(DeclareBlockers).Should().NotBeEmpty().And.OnlyContain(n => n == 4);
        seen.Pool(CombatDamage).Should().NotBeEmpty().And.OnlyContain(n => n == 4);
        seen.Pool(PostCombatMain).Should().NotBeEmpty().And.OnlyContain(n => n == 0);
        t.Problems.Should().BeEmpty();
    }

    [Fact]
    public async Task LeylineTyrantKeepsOnlyTheOriginalRedUnitsAcrossStepsPhasesAndTurns()
    {
        const string name = "Leyline Tyrant";
        var table = Table(battlefield: [name, "Mountain", "Island", "Haven of the Spirit Dragon"]);
        var mountain = table.In(table.Alice, ZoneType.Battlefield, "Mountain");
        var island = table.In(table.Alice, ZoneType.Battlefield, "Island");
        var haven = table.In(table.Alice, ZoneType.Battlefield, "Haven of the Spirit Dragon");
        IReadOnlyList<ManaUnit>? red = null;
        var heldOnOpponentsTurn = false;

        await Play(table, _ =>
        {
            var units = table.Alice.ManaPool.Units;
            if (table.AliceTurn && table.Facade.CurrentPhase == Upkeep && units.Length == 3)
                red = units.Where(unit => unit.Color == ManaColor.Red).ToArray();
            if (red is null || (table.AliceTurn && table.Facade.CurrentPhase == Upkeep)) return;
            units.Should().Equal(red);
            table.Alice.ManaPool.CountsFor(ManaSpendContext.None).Red.Should().Be(1);
            heldOnOpponentsTurn |= !table.AliceTurn;
        }, maxTurns: 2, At(Upkeep,
            () => new ActivateManaAbilityCommand(mountain.InstanceId, "R"),
            () => new ActivateManaAbilityCommand(island.InstanceId, "U"),
            () => new ActivateManaAbilityCommand(haven.InstanceId, "R")));

        red.Should().HaveCount(2).And.ContainSingle(unit => unit.Restriction != null);
        heldOnOpponentsTurn.Should().BeTrue();
        table.Problems.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RemovingLeylineTyrantHonorsTheOriginalManaExpiry(bool firebending, bool removeEarly)
    {
        const string tyrantName = "Leyline Tyrant";
        var table = LiveTable.Create(
            new Seat(Hand: ["Memnite"], Battlefield: firebending ? [tyrantName] : [tyrantName, "Birgi, God of Storytelling"]),
            new Seat(Hand: ["Path to Exile"], Battlefield: ["Plains"]));
        using var facade = table.Facade;
        var tyrant = table.In(table.Alice, ZoneType.Battlefield, tyrantName);
        var path = table.In(table.Bob, ZoneType.Hand, "Path to Exile");
        var memnite = table.In(table.Alice, ZoneType.Hand, "Memnite");
        if (firebending)
        {
            var roku = AvatarRokuFactory.Create(table.Alice, facade.Zones, facade.Triggers);
            table.PlaceBuilt(table.Alice, roku);
            table.Attack.Add(roku.InstanceId);
        }

        table.PreferTargets.Add(tyrant.InstanceId);
        var removal = (firebending, removeEarly) switch
        {
            (true, true) => DeclareBlockers,
            (true, false) => PostCombatMain,
            (false, true) => PostCombatMain,
            _ => Upkeep,
        };
        var next = removal switch
        {
            DeclareBlockers => CombatDamage,
            PostCombatMain => End,
            _ => Draw,
        };
        var amount = firebending ? 4 : 1;
        var onAliceTurn = firebending || removeEarly;
        var before = -1;
        var afterPath = -1;
        var atNextStep = -1;
        var afterOriginalExpiry = -1;

        await table.RunAsync(firebending ? _ => null : table.InMain(() => LiveTable.Cast(memnite)), _ =>
        {
            if (table.StackCount != 0) return null;
            var phase = facade.CurrentPhase;
            var red = table.Alice.ManaPool.Red;
            if (table.AliceTurn == onAliceTurn && phase == removal)
            {
                if (before < 0)
                {
                    before = red;
                    return LiveTable.Cast(path);
                }
                if (tyrant.Zone == ZoneType.Exile) afterPath = red;
            }
            if (before >= 0 && table.AliceTurn == onAliceTurn && phase == next)
                atNextStep = red;
            if (before >= 0 && (firebending ? table.AliceTurn && phase == End : !table.AliceTurn && phase == Draw))
                afterOriginalExpiry = red;
            return null;
        }, maxTurns: 2);

        table.Problems.Should().BeEmpty();
        tyrant.Zone.Should().Be(ZoneType.Exile);
        before.Should().Be(amount);
        afterPath.Should().Be(amount, "losing the retention ability does not empty mana mid-step");
        atNextStep.Should().Be(removeEarly ? amount : 0);
        afterOriginalExpiry.Should().Be(0);
    }

    // ---- the class --------------------------------------------------------

    /// <summary>Legacy retention implementations with a game above.</summary>
    private static readonly string[] KeepsMana =
        ["Karn, Legacy Reforged", "Birgi, God of Storytelling", "Avatar Roku", "Leyline Tyrant"];

    // These legacy cards have separate face text in the seed.
    private static readonly string[] TwoFaced = ["Birgi, God of Storytelling", "Avatar Roku"];

    private static readonly Regex KeepsManaText = new(
        @"don't lose (unspent|this|that)|doesn't lose (this|that)|would lose unspent mana|mana lasts until|mana doesn't empty",
        RegexOptions.IgnoreCase);

    [Fact]
    public void EveryImplementedCardThatKeepsMana_IsInTheTable()
    {
        var repo = new EmbeddedCardRepository();
        var needsLegacyGame = ImplementedCardNames.All
            .Where(n => repo.GetByName(n) is { OracleText: { } text } card && KeepsManaText.IsMatch(text)
                && !HasProvedRetentionDefinition(card));

        needsLegacyGame.Concat(TwoFaced).Should().BeEquivalentTo(KeepsMana,
            "each printed mana retention line needs the proved typed trigger on its own face or a legacy game here");
    }

    private static bool HasProvedRetentionDefinition(CardEntity card)
    {
        if (NamedCardFactory.DeclaredDefinitionOf(card.Name) is not { } definition) return false;
        var lines = PrintedLines.Of(card).Where(line => line.Number != 0 && KeepsManaText.IsMatch(line.Text)).ToArray();
        if (lines.Length == 0) return false;

        var family = new TriggeredLineFamily();
        foreach (var group in lines.GroupBy(line => line.Face ?? card.Name, StringComparer.Ordinal))
        {
            var abilities = definition.Faces.SingleOrDefault(face => face.Printed.Name == group.Key)
                ?.Abilities.OfType<TriggeredAbilityDef>().ToList();
            if (abilities is null) return false;

            foreach (var line in group)
            {
                if (family.Read(card, line) is not { } reading || TriggeredLineFamily.Frame(reading) is not { } expected
                    || TriggerProduct.InstructionOf(expected.Effect) is not ProducedManaStaysRow || !abilities.Remove(expected))
                    return false;
            }
        }
        return true;
    }

    // ---- harness ----------------------------------------------------------

    private static LiveTable Table(string[]? hand = null, string[]? battlefield = null) =>
        LiveTable.Create(new Seat(Hand: hand, Battlefield: battlefield), new Seat());

    private sealed record Script(StepStateType Step, Queue<Func<GameCommand>> Commands);

    private static Script At(StepStateType step, params Func<GameCommand>[] commands) => new(step, new(commands));

    /// <summary>Alice's pool as her client is shown it, at each of her priority prompts.</summary>
    private sealed class Seen
    {
        public List<(bool AliceTurn, StepStateType Step, int Total)> Prompts { get; } = new();
        public IEnumerable<int> Pool(StepStateType step) =>
            Prompts.Where(p => p.AliceTurn && p.Step == step).Select(p => p.Total).ToList();
        public IEnumerable<int> PoolOnBobsTurn => Prompts.Where(p => !p.AliceTurn).Select(p => p.Total).ToList();
    }

    private static Task<Seen> Play(LiveTable t, Action<PromptDto>? observe, params Script[] scripts) =>
        Play(t, observe, maxTurns: 1, scripts);

    private static async Task<Seen> Play(LiveTable t, Action<PromptDto>? observe, int maxTurns, params Script[] scripts)
    {
        var seen = new Seen();
        await t.RunAsync(
            p =>
            {
                var pool = t.Facade.GetStateFor(t.Alice.Id)!.Players.Single(x => x.Id == t.Alice.Id).Mana;
                seen.Prompts.Add((t.AliceTurn, t.Facade.CurrentPhase,
                    pool.White + pool.Blue + pool.Black + pool.Red + pool.Green + pool.Generic));
                observe?.Invoke(p);
                if (!t.AliceTurn || t.StackCount > 0) return null;
                var script = scripts.FirstOrDefault(s => s.Step == t.Facade.CurrentPhase && s.Commands.Count > 0);
                return script?.Commands.Dequeue()();
            },
            maxTurns: maxTurns);
        return seen;
    }
}
