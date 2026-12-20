using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed partial class RhonasInAGameTests
{
    internal const string Rhonas = "Rhonas the Indomitable";
    private const string Family = "line." + PumpUntilEndOfTurnFamily.FamilyName;
    private const string Partition = PumpUntilEndOfTurnFamily.ActivatedOtherTrample;
    private const string Pump = "{2}{G}: Another target creature gets +2/+0 and gains trample until end of turn.";

    [Fact]
    public Task TheActualCardPaysForAndGrantsItsOtherCreaturePump() => Plays(Rhonas);

    [Fact]
    public async Task TheProofKillsRemovalAndMutationsToTheAmountCostOrTargetedWording()
    {
        var proof = ProofRunner.For(new PumpUntilEndOfTurnProof());
        var reading = proof.Cases.Should().ContainSingle(node => proof.PartitionOf(node) == Partition).Which;
        await proof.Baseline(reading);
        (await proof.KillsLineRemoval(reading)).Should().BeTrue();
        foreach (var mutant in proof.Mutations(reading))
            (await proof.Kills(reading, mutant)).Should().BeTrue("the original text requires {0}", mutant);
    }

    [Theory]
    [InlineData("{X}{G}: Another target creature gets +2/+0 and gains trample until end of turn.")]
    [InlineData("{2}{G}, {T}: Another target creature gets +2/+0 and gains trample until end of turn.")]
    [InlineData("{2}{G}: Target creature gets +2/+0 and gains trample until end of turn.")]
    [InlineData("{2}{G}: Another target creature you control gets +2/+0 and gains trample until end of turn.")]
    [InlineData("{2}{G}: Another target creature gets +2/+0 and gains flying until end of turn.")]
    [InlineData("{2}{G}: Another target creature gets +2/+0 and gains trample until end of turn. Activate only as a sorcery.")]
    public void OtherTargetCostsWordingsOrTimingStayOutsideThisPartition(string line)
    {
        var row = new CardEntity { Name = Rhonas, TypeLine = "Creature", OracleText = line };
        new PumpUntilEndOfTurnFamily().Read(row, line).Should().BeNull();
        var printed = PrintedLines.Of(row).Should().ContainSingle(occurrence => occurrence.Number == 1).Which;
        PumpUntilEndOfTurnFamily.ReadFrame(row, printed).Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyTheActualOwnedOccurrenceReadsAndBindsBesideAQuotedDuplicate(bool ownFirst)
    {
        var quoted = $"Equipped creature has “Flying\n{Pump}”";
        var row = new CardEntity
        {
            Name = "Fixture",
            TypeLine = "Creature",
            OracleText = ownFirst ? $"{Pump}\n{quoted}" : $"{quoted}\n{Pump}",
        };
        var family = new PumpUntilEndOfTurnFamily();
        family.Read(row, Pump).Should().BeNull("a detached string cannot identify an occurrence");
        var line = PrintedLines.Of(row).Where(line => family.Read(row, line) is not null).Should().ContainSingle().Which;
        line.Number.Should().Be(ownFirst ? 1 : 3);
        var reading = family.Read(row, line)!;
        var frame = (ActivatedAbilityDef)family.Define(reading)!.Value.Single();
        frame.Targets.Should().ContainSingle().Which.Rules.NotItsSource.Should().BeTrue();
        using var game = new TestGame();
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        OracleActivatedAbilityBinder.BindPrinted(bearer, row, game.Alice);
        ActivationOf(bearer).Definition.Should().Be(frame);

        var withoutTrample = new ActivatedAbilityDef(frame.Costs, frame.Targets, new EffectDef.ModifyPt(new Affected.Target(0),
            new QuantityDef.Fixed(2), new QuantityDef.Fixed(0), DurationDef.UntilEndOfTurn), frame.Timing);
        var withoutAnother = new ActivatedAbilityDef(frame.Costs, Seq.Of(TargetSpec.CreaturePermanent), frame.Effect, frame.Timing);
        var writer = (IAbilitySourceWriter)family;
        writer.TryWriteAbility(withoutTrample, row.Name).Should().BeNull();
        writer.TryWriteAbility(withoutAnother, row.Name).Should().BeNull();
        writer.TryWriteAbility(frame, row.Name).Should().NotBeNull();
    }

    internal static async Task Plays(string name)
    {
        using var game = new TestGame();
        var rhonas = (Permanent)game.Place(game.Alice, name);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ability = ActivationOf(rhonas);
        ability.Label.Should().Be(Pump);
        rhonas.Tap();
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(2);
        game.AddMana(game.Alice, "G");
        (await game.ActivateAsync(game.Alice, ability, bear)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
        rhonas.IsTapped.Should().BeTrue("the ability asks only for mana");
        CheckPump(bear, false);
        await game.ResolveAsync();
        CheckPump(bear, true);
        CombatAbilities.HasTrample(rhonas).Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DeckBuiltRhonasPaysToEnableItsOwnAttackAndBothCreaturesDealCombatDamage(int seats)
    {
        const string commander = "Ghalta, Primal Hunger";
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Rhonas], repository, seats).Should().BeEmpty();
        DeckCheck.Problems([new(commander, 1, IsCommander: true), new(Rhonas, 1), new("Forest", 98)],
            [], GameFormat.Commander, repository, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: [Rhonas, .. Enumerable.Repeat("Forest", 98)], Commanders: [commander]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Alice;
        var foe = game.Players[^1];
        var rhonas = (Permanent)you.Zones.Library.GetCards().Single(card => card.Name == Rhonas);
        game.Services.Zones.MoveCard(rhonas, ZoneType.Library, ZoneType.Hand);
        game.AddMana(you, "2G");
        (await game.CastAsync(you, rhonas)).Should().BeTrue();
        await game.ResolveAsync();
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        var large = (Permanent)game.Place(foe, "Craw Wurm");
        large.Counters.Add(CounterType.PlusOnePlusOne, 2);
        var small = (Permanent)game.Place(foe, "Runeclaw Bear");

        CanAttack(game, rhonas).Should().BeFalse("its own power and the opposing Wurm cannot satisfy the restriction");
        game.AddMana(you, "2G");
        (await game.ActivateAsync(you, ActivationOf(rhonas), bear)).Should().BeTrue("its ability has no tap cost");
        await game.ResolveAsync();
        CanAttack(game, rhonas).Should().BeFalse("it was cast this turn");
        CanBlock(game, rhonas, large).Should().BeTrue();
        await game.RunTurnAsync(you);
        CheckPump(bear, false);
        rhonas.ClearSummoningSickness();
        game.Script(you).QueueTargets([bear]);
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.AddMana(you, "2G");
            return new PriorityAction.ActivateAbility(ActivationOf(rhonas), []);
        });
        game.Script(you).QueueAttackers(new CombatPlan([new(rhonas, foe), new(bear, foe)]));
        game.Script(foe).QueueBlockers(new BlockPlan([new(large, rhonas), new(small, bear)]));
        await game.RunTurnAsync(you);

        foe.LifeTotal.Should().Be(38);
        game.Players.Where(player => player != foe).Should().OnlyContain(player => player.LifeTotal == 40);
        large.Zone.Should().Be(ZoneType.Graveyard, "deathtouch destroys an 8/6 after five damage");
        rhonas.Zone.Should().Be(ZoneType.Battlefield, "indestructible survives eight damage");
        small.Zone.Should().Be(ZoneType.Graveyard);
        CheckPump(bear, false);
        rhonas.Untap();
        CanAttack(game, rhonas).Should().BeFalse("cleanup ends the +2 power");
    }

    [Fact]
    public void AttackAndBlockUseAnotherControlledCreaturesCurrentPower()
    {
        using var game = new TestGame();
        var rhonas = (Permanent)game.Place(game.Alice, Rhonas);
        var witness = (Permanent)game.Place(game.Alice, "Hill Giant");
        var foe = (Permanent)game.Place(game.Bob, "Craw Wurm");
        CanAttack(game, rhonas).Should().BeFalse();
        CanBlock(game, rhonas, foe).Should().BeFalse();
        witness.Counters.Add(CounterType.PlusOnePlusOne, 1);
        witness.GetEffectivePower().Should().Be(4);
        witness.Tap();
        CanAttack(game, rhonas).Should().BeTrue();
        CanBlock(game, rhonas, foe).Should().BeTrue();
        game.Services.Effects.Register(ControlEffects.Gain(witness, game.Bob));
        CanAttack(game, rhonas).Should().BeFalse();
        CanBlock(game, rhonas, foe).Should().BeFalse();
    }

    [Fact]
    public async Task LosingTheEnablerAfterBlocksDoesNotRemoveRhonasFromCombat()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var rhonas = (Permanent)game.Place(game.Alice, Rhonas);
        var witness = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var attacker = (Permanent)game.Place(game.Bob, "Ancient Brontodon");
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new(rhonas, attacker)]));
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            CanBlock(game, rhonas, attacker).Should().BeTrue();
            game.Leave(witness, ZoneType.Exile);
            CanBlock(game, rhonas, attacker).Should().BeFalse();
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Bob);

        game.Alice.LifeTotal.Should().Be(20);
        rhonas.Zone.Should().Be(ZoneType.Battlefield);
        attacker.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task EverySeatsOtherCreatureCanBeChosen()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var rhonas = (Permanent)game.Place(game.Alice, Rhonas);
        var own = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var next = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var last = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        game.Place(game.Carol, "Forest");
        Candidates(game, game.Alice, rhonas).Should().BeEquivalentTo(new[] { own, next, last });
        await PayAndResolve(game, game.Alice, rhonas, last);
        CheckPump(last, true);
        CheckPump(next, false);
        CheckPump(own, false);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task ANewControllerPaysAndAChangeOfTargetControllerKeepsTheTargetLegal()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var rhonas = (Permanent)game.Place(game.Alice, Rhonas);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(rhonas, game.Carol));
        game.AddMana(game.Carol, "2G");
        (await game.ActivateAsync(game.Carol, ActivationOf(rhonas), bear)).Should().BeTrue();
        game.Carol.ManaPool.Total.Should().Be(0);
        game.Services.Effects.Register(ControlEffects.Gain(bear, game.Carol));
        game.Services.Effects.Register(ControlEffects.Gain(rhonas, game.Bob));
        await game.ResolveAsync();
        CheckPump(bear, true);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task TheCopysActivationExcludesItsOwnSourceAndCanTargetTheOriginal()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var rhonas = (Permanent)game.Place(game.Alice, Rhonas);
        var copy = TokenFactory.CreateCopies(rhonas, game.Carol, zones: game.Services.Zones).Single();
        Candidates(game, game.Carol, copy).Should().Equal(rhonas);
        CanAttack(game, rhonas).Should().BeFalse("the opponent's copy has power 5");
        await PayAndResolve(game, game.Carol, copy, rhonas);
        rhonas.GetEffectivePower().Should().Be(7);
        CombatAbilities.HasTrample(rhonas).Should().BeTrue();
        CombatAbilities.HasTrample(copy).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ADepartedSourceLeavesItsAbilityAndAReenteredTargetIsANewObject(bool blinkTarget)
    {
        using var game = new TestGame();
        var rhonas = (Permanent)game.Place(game.Alice, Rhonas);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var targetRef = bear.Ref;
        game.AddMana(game.Alice, "2G");
        (await game.ActivateAsync(game.Alice, ActivationOf(rhonas), bear)).Should().BeTrue();
        game.Leave(rhonas, ZoneType.Graveyard);
        if (blinkTarget)
        {
            game.Leave(bear, ZoneType.Exile);
            game.Services.Zones.MoveCard(bear, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
            bear.Ref.Should().NotBe(targetRef);
        }
        await game.ResolveAsync();
        CheckPump(bear, !blinkTarget);
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Theory]
    [InlineData(nameof(ChooseTargetsCommand))]
    [InlineData(nameof(ChooseManaCommand))]
    public async Task CancellingTargetsOrManaLeavesAllSourcesUntapped(string cancelled)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Rhonas, "Forest", "Plains", "Mountain"]),
            new Seat(Battlefield: ["Grizzly Bears"]));
        using var facade = table.Facade;
        var rhonas = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Rhonas);
        var bear = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(bear.InstanceId);
        table.CancelAt = prompt => prompt.ExpectedKinds.Contains(cancelled);

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(rhonas.InstanceId, ActivationOf(rhonas).Id)));

        table.Problems.Should().BeEmpty();
        table.Prompts.Should().Contain(prompt => prompt.ExpectedKinds.Contains(cancelled)
            && prompt.ExpectedKinds.Contains(nameof(CancelCastCommand)));
        table.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Should().OnlyContain(card => !card.IsTapped);
        table.StackCount.Should().Be(0);
        CheckPump(bear, false);
    }

    private static bool CanAttack(TestGame game, Permanent creature) =>
        ConditionalCombatRestrictionInAGameTests.CanAttack(game, creature);

    private static bool CanBlock(TestGame game, Permanent creature, Permanent attacker) =>
        ConditionalCombatRestrictionInAGameTests.CanBlock(game, creature, attacker);

    private static IReadOnlyList<object> Candidates(TestGame game, Player actor, Permanent source) =>
        TargetEvaluator.Candidates(ActivationOf(source).TargetRequests.Single().Spec, game.Context(actor), new TargetChooser(actor, source));

    private static ActivatedAbility ActivationOf(Permanent source) =>
        source.Abilities.OfType<ActivatedAbility>().Should().ContainSingle(ability => ability.TargetRequests.Count == 1).Which;

    private static async Task PayAndResolve(TestGame game, Player payer, Permanent source, Permanent target)
    {
        game.AddMana(payer, "2G");
        (await game.ActivateAsync(payer, ActivationOf(source), target)).Should().BeTrue();
        payer.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
    }

    private static void CheckPump(Permanent bear, bool received)
    {
        (bear.GetEffectivePower(), bear.GetEffectiveToughness()).Should().Be((received ? 4 : 2, 2));
        CombatAbilities.HasTrample(bear).Should().Be(received);
    }
}
