using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static Majik.Core.Api.Tests.Families.EntersDamageTargetOpponentLinesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed partial class EntersDamageTargetOpponentProofTests
{
    private const string FamilyId = "line." + FamilyName;
    private readonly ITestOutputHelper _output;

    public EntersDamageTargetOpponentProofTests(ITestOutputHelper output) => _output = output;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(12)]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public Task Baseline_DealsTheReadAmount(int amount) =>
        ProofRunner.For(new EntersDamageTargetOpponentProof()).Baseline(EntersDamageTargetOpponentProof.Read(amount));

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task DifferentOwner() => new EntersDamageTargetOpponentProof().Sweep("", Variant.ControlChange, Plays, _output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThirdSeat() => new EntersDamageTargetOpponentProof().Sweep("", Variant.ThreeSeats, Plays, _output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task TokenCopy() => new EntersDamageTargetOpponentProof().Sweep("", Variant.Copy, Plays, _output);

    [Fact]
    public async Task BecomingACopyOnTheBattlefieldDoesNotTrigger()
    {
        using var game = new TestGame();
        var desert = game.Place(game.Bob, Backwoods);
        var stage = (Permanent)game.Place(game.Alice, "Thespian's Stage");
        var original = stage.Ref;
        var damage = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, stage.Abilities.OfType<ActivatedAbility>().Single(), desert)).Should().BeTrue();

        await game.ResolveAsync();

        stage.GetEffectiveName().Should().Be(Backwoods);
        stage.Ref.Should().Be(original);
        damage.Should().BeEmpty();
        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.Should().Contain(desert);
    }

    [Fact]
    public async Task EveryPrintedReadingAndItsMutationsAreAudited()
    {
        var reader = new EntersDamageTargetOpponentFamily();
        var lines = FamilyCards.PoolLines().SelectMany(row => row.Lines.Select(line => (row.Card, line.RecordText)))
            .Where(line => line.RecordText.StartsWith("When this land enters, it deals ", StringComparison.Ordinal)
                && line.RecordText.EndsWith(" damage to target opponent.", StringComparison.Ordinal)).ToArray();
        lines.Should().HaveCount(10);
        foreach (var (card, text) in lines)
        {
            var reading = Assert.IsType<LineReading>(reader.Read(card, text));
            reader.TryRender(reading).Should().Be(text);
            reader.Uncite(reader.Cite(reading), card).Should().Be(reading);
        }

        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == FamilyId).ToArray();
        FamilyAudit.Cells([family], cells, FamilyRegistry.IsRealGame).Should().BeEmpty();
        (await FamilyAudit.Readings([family], cells)).Should().BeEmpty();
        (await FamilyAudit.Mutations([family])).Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HexproofOpponentsAreExcludedAndWithNeitherLegalTheTriggerIsRemoved(bool both)
    {
        using var game = new TestGame(carol: new());
        await game.EnterAsync(game.Bob, "Leyline of Sanctity");
        if (both) await game.EnterAsync(game.Carol, "Leyline of Sanctity");
        game.Place(game.Carol, "Forest");
        if (!both) game.Script(game.Alice).QueueTargets([game.Carol]);
        var damage = game.Record<DamageDealtEvent>();
        var stacked = game.Record<StackObjectAddedEvent>();
        var desert = await game.EnterAsync(game.Alice, Backwoods);

        await game.ResolveAsync();

        if (both)
        {
            stacked.Should().BeEmpty();
            damage.Should().BeEmpty();
            game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
        }
        else
        {
            game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.Should().Equal(game.Carol);
            damage.Should().ContainSingle().Which.SourceCard.Should().BeSameAs(desert);
        }
        game.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, both ? 20 : 19);
    }

    [Theory]
    [InlineData("target concedes")]
    [InlineData("controller concedes")]
    [InlineData("target gains hexproof")]
    [InlineData("source changes hands")]
    public async Task TheStackedAbilityKeepsItsControllerAndTarget(string response)
    {
        using var game = new TestGame(carol: new());
        game.Script(game.Bob).QueueTargets([game.Carol]);
        var damage = game.Record<DamageDealtEvent>();
        var desert = ControlledNotOwned.Put(game, game.Alice, game.Bob, Backwoods);
        Task? conceded = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var trigger = game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>().Which;
            trigger.Controller.Should().BeSameAs(game.Bob);
            trigger.ChosenTargets.Single().Should().Equal(game.Carol);
            switch (response)
            {
                case "target concedes": conceded = game.Game.ConcedeWhenNextChecked(game.Carol); break;
                case "controller concedes": conceded = game.Game.ConcedeWhenNextChecked(game.Bob); break;
                case "target gains hexproof": game.Enter(game.Carol, "Leyline of Sanctity"); break;
                case "source changes hands":
                    game.Services.Effects.Register(ControlEffects.Gain(desert, game.Carol));
                    desert.Controller.Should().BeSameAs(game.Carol);
                    break;
            }
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();
        if (conceded is not null) await conceded.WaitAsync(HangGuard.Bound);

        var hit = response == "source changes hands";
        damage.Should().HaveCount(hit ? 1 : 0);
        if (hit) damage.Single().TargetPlayer.Should().BeSameAs(game.Carol);
        game.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, hit ? 19 : 20);
        game.Script(game.Bob).TargetRequestsSeen.Should().ContainSingle();
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task OneUsePreventionStopsJustOneTriggerAndEmitsNoDamageEvent()
    {
        using var game = new TestGame();
        game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));
        var damage = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await game.EnterAsync(game.Alice, Backwoods);
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(20);
        damage.Should().BeEmpty();

        game.Script(game.Alice).QueueTargets([game.Bob]);
        var second = await game.EnterAsync(game.Alice, "Jagged Barrens");
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(19);
        damage.Should().ContainSingle().Which.SourceCard.Should().BeSameAs(second);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task TheTargetChoosesBetweenPreventionAndRedirection(int choice, bool redirected)
    {
        using var game = new TestGame(carol: new());
        var protectedPlayer = (Permanent)game.Place(game.Bob, "Forest");
        game.Services.Replacements.Register(new PreventAllDamageToPlayerShield(protectedPlayer));
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => intent.TargetPlayer == game.Bob,
            (intent, _) => intent with { TargetPlayer = game.Carol }, tag: "Redirect to Carol"));
        game.Script(game.Bob).QueueReplacementOrder(choice);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        var hits = game.Record<DamageDealtEvent>();
        var land = await game.EnterAsync(game.Alice, Backwoods);

        await game.ResolveAsync();

        game.Script(game.Bob).ReplacementOrdersAsked.Should().ContainSingle().Which.Should().HaveCount(2);
        hits.Should().HaveCount(redirected ? 1 : 0);
        if (redirected)
        {
            var hit = hits.Single();
            (hit.SourceCard, hit.TargetPlayer, hit.Amount).Should().Be((land, game.Carol, 1));
        }
        game.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, redirected ? 19 : 20);
    }

    [Fact]
    public async Task CounteringTheTriggerLeavesTheDesertTappedAndDealsNoDamage()
    {
        using var game = new TestGame();
        var counter = game.Place(game.Bob, "Tale's End", ZoneType.Hand);
        game.AddMana(game.Bob, "1U");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var stack = game.Services.Stack;
            game.Script(game.Bob).QueueTargets([new StackEntry(stack.Top!, stack.TopEntryId!.Value)]);
            return new PriorityAction.CastSpell(counter, []);
        });
        var damage = game.Record<DamageDealtEvent>();
        var desert = (Permanent)await game.EnterAsync(game.Alice, Backwoods);

        await game.ResolveAsync();

        counter.Zone.Should().Be(ZoneType.Graveyard);
        desert.Zone.Should().Be(ZoneType.Battlefield);
        desert.IsTapped.Should().BeTrue();
        damage.Should().BeEmpty();
    }

    [Fact]
    public async Task SimultaneousEntriesStackInApnapOrderAndAReplacedEntryDoesNotTrigger()
    {
        using var game = new TestGame(carol: new());
        var active = game.Place(game.Alice, Backwoods, ZoneType.Hand);
        var nonactive = game.Place(game.Alice, "Jagged Barrens", ZoneType.Hand);
        var exiled = game.Place(game.Alice, "Lush Oasis", ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == exiled && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { ToZone = ZoneType.Exile }));
        var events = game.Record<CardMovedEvent>();
        var damage = game.Record<DamageDealtEvent>();
        var stacked = game.Record<StackObjectAddedEvent>();
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Carol).QueueTargets([game.Alice]);

        game.Services.Zones.MoveCardsTo(
        [
            new ZoneMove(nonactive, ZoneType.Battlefield, game.Carol),
            new ZoneMove(exiled, ZoneType.Battlefield, game.Bob),
            new ZoneMove(active, ZoneType.Battlefield, game.Alice),
        ]);

        var entries = events.Where(e => e.ToZone == ZoneType.Battlefield).ToArray();
        entries.Select(e => e.Card).Should().BeEquivalentTo([active, nonactive]);
        entries[0].Simultaneous.Should().NotBeNull().And.BeSameAs(entries[1].Simultaneous);
        exiled.Zone.Should().Be(ZoneType.Exile);
        game.Services.Triggers.QueuedSince(0).Select(t => t.Source).Should().BeEquivalentTo([active, nonactive]);
        damage.Should().BeEmpty();

        await game.ResolveAsync();

        stacked.Select(e => e.StackObject).OfType<ITriggeredAbility>().Select(t => t.Source).Should().Equal(active, nonactive);
        damage.Select(e => (e.SourceCard, e.TargetPlayer)).Should().Equal((nonactive, game.Alice), (active, game.Bob));
        game.Players.Select(p => p.LifeTotal).Should().Equal(19, 19, 20);
    }
}

public sealed class EntersDamageTargetOpponentProof : WholeLineProof<EntersDamageTargetOpponentFamily>
{
    private static int Amount(LineReading reading) => int.Parse(reading.Parameters, CultureInfo.InvariantCulture);

    internal static LineReading Read(int amount) => new(FamilyName, amount.ToString(CultureInfo.InvariantCulture), "land");

    protected override CardEntity Host(LineReading reading) =>
        new() { Name = "Fixture Desert", TypeLine = "Land — Desert", OracleText = Family.TryRender(reading) };

    public override void Arrange(LineReading reading, Scene scene)
    {
        scene.Game.Script(scene.You).QueueTargets([scene.Game.Bob]);
        scene.Facts["damage"] = scene.Game.Record<DamageDealtEvent>();
    }

    protected override async Task PlayReading(LineReading reading, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Land("Fixture Desert");
        if (!omitLine) definition.WithAbility(Family.Define(reading)!.Value.Single());
        var land = (Card)DefinitionBuild.Build(definition.Build(), scene.You);
        scene.Facts["source"] = await scene.Game.EnterAsync(scene.You, land);
        await scene.Game.ResolveAsync();
    }

    public override void Check(LineReading reading, Scene scene, Snapshot before, Snapshot after)
    {
        after[1].Life.Should().Be(before[1].Life - Amount(reading));
        after[0].Life.Should().Be(before[0].Life);
        ((IReadOnlyList<DamageDealtEvent>)scene.Facts["damage"]!).Should().ContainSingle().Which
            .SourceCard.Should().BeSameAs(scene.Facts["source"]);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading reading) =>
        [Read(Amount(reading) + 1), Read(0)];
}
