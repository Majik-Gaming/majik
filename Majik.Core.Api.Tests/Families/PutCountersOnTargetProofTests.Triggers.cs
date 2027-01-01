using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The dies, attacks, enters-or-dies and enters-or-attacks triggers of the family (#6120, part 3): the cells it owes besides
/// the baseline and the sweeps, and the plan's adversarial cases. Each game builds the one ability from its reading, so a
/// partition is proved by the words it reads, not by one card.
/// </summary>
public sealed partial class PutCountersOnTargetProofTests
{
    // CR 603.2. The text binder consumes the entire paragraph before the older single-event scan.
    [Fact]
    public void PrintedAndGeneratedCards_HaveTheSameSingleTriggerForEachNewLine()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        foreach (var name in TriggerReleases())
        {
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            var source = game.Game.CreateCard(game.Alice, name);
            static bool IsCounterTrigger(TriggeredAbility ability) =>
                ability.Program is TriggerProgram.FrameProgram { Frame.Effect: EffectDef.PutCounters };

            var printed = OracleTriggeredAbilityBinder.Bind(source, row, game.Alice).Where(IsCounterTrigger).Should().ContainSingle(name).Which;
            var generated = source.Abilities.OfType<TriggeredAbility>().Where(IsCounterTrigger).Should().ContainSingle(name).Which;
            printed.Program.Should().NotBeNull().And.Be(generated.Program, name);
        }
    }

    /// <summary>A creature with the one ability the reading stands for, owned by <paramref name="owner"/>.</summary>
    private static Card Fixture(Player owner, string partition, string target = "target creature", string kind = "+1/+1",
        int count = 1, int power = 2, int toughness = 2)
    {
        var reading = new LineReading(PutCountersOnTargetFamily.FamilyName, $"{partition};{kind};{count};{target}", "this creature");
        var frame = PutCountersOnTargetFamily.Frame(reading) ?? throw new InvalidOperationException(reading.Parameters);
        var definition = CardDefinition.Creature("Fixture", "", power, toughness).WithAbility(frame);
        return (Card)DefinitionBuild.Build(definition.Build(), owner);
    }

    /// <summary>The event that first triggers the ability: it enters, it dies or it attacks. The stack holds the ability
    /// while <paramref name="whileStacked"/> runs, then it resolves. Targets are queued by the caller.</summary>
    private static async Task<Permanent> Happen(TestGame game, Player you, Player foe, string partition, Card card,
        Action<Permanent>? whileStacked = null)
    {
        Permanent source;
        if (PutCountersOnTargetProof.Enters(partition)) source = (Permanent)await game.EnterAsync(you, card);
        else
        {
            source = (Permanent)game.Place(you, card);
            source.ClearSummoningSickness();
        }
        var step = partition == Attacks ? StepStateType.DeclareAttackers : StepStateType.PreCombatMain;
        if (whileStacked is not null)
            game.Script(you).QueuePriorityAt(step, _ =>
            {
                whileStacked(source);
                return PriorityAction.Pass;
            });
        if (partition == Attacks)
        {
            game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, foe)]));
            await game.RunTurnAsync(you);
            return source;
        }
        if (partition == Dies) DiesDrawProof.Kill(game, source);
        await game.ResolveAsync();
        return source;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PerrieCanShieldAnOpponentsCreature(int seats)
    {
        const string name = "Perrie, the Pulverizer";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var reading = Assert.Single(PrintedLines.Of(row).Select(line => Reader.Read(row, line)).OfType<LineReading>());
        var frame = PutCountersOnTargetFamily.Frame(reading)!;
        var definition = CardDefinition.Creature(name, "", 3, 3).WithAbility(frame).Build();
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var enemy = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        var source = (Permanent)DefinitionBuild.Build(definition, game.Alice);
        game.Script(game.Alice).QueueTargets([enemy]);

        await game.EnterAsync(game.Alice, source);
        await game.ResolveAsync();

        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Contains(ally, request.LegalCandidates);
        Assert.Contains(source, request.LegalCandidates);
        Assert.Contains(enemy, request.LegalCandidates);
        Assert.Equal(0, ally.Counters.Count(CounterType.Shield));
        Assert.Equal(1, enemy.Counters.Count(CounterType.Shield));
        Assert.Equal(0, DamageFunnel.Deal(enemy, 2, ally));
        Assert.Equal(2, DamageFunnel.Deal(enemy, 2, ally));
    }

    // CR 608.2b, 400.7: the target chosen as the ability goes on the stack is the only one, and it must still be legal; the
    // source's leaving takes nothing from the ability (CR 113.7a).
    [Theory]
    [InlineData(Dies, "source leaves", true)]
    [InlineData(Dies, "target leaves", false)]
    [InlineData(Dies, "target gains hexproof", false)]
    [InlineData(Attacks, "source leaves", true)]
    [InlineData(Attacks, "target leaves", false)]
    [InlineData(Attacks, "target gains hexproof", false)]
    [InlineData(EntersOrDies, "source leaves", true)]
    [InlineData(EntersOrDies, "target leaves", false)]
    [InlineData(EntersOrDies, "target gains hexproof", false)]
    [InlineData(EntersOrAttacks, "source leaves", true)]
    [InlineData(EntersOrAttacks, "target leaves", false)]
    [InlineData(EntersOrAttacks, "target gains hexproof", false)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Dies)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Attacks)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = EntersOrDies)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = EntersOrAttacks)]
    public async Task TheStackedTargetRemainsTheOnlyTarget_WhateverTheTrigger(string partition, string change, bool applies)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var target = (Creature)game.Place(game.Carol, "Grizzly Bears");
        var card = Fixture(game.Alice, partition);
        game.Script(game.Alice).QueueTargets([target]);
        await Happen(game, game.Alice, game.Bob, partition, card, source =>
        {
            var trigger = game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>().Subject;
            trigger.ChosenTargets.SelectMany(group => group).Should().ContainSingle().Which.Should().BeSameAs(target);
            Count(target).Should().Be(0);
            switch (change)
            {
                case "source leaves":
                    game.Services.Zones.MoveCard(source, source.Zone, ZoneType.Exile);
                    break;
                case "target leaves": game.Leave(target, ZoneType.Exile); break;
                case "target gains hexproof": EffectDef.GrantKeywords.GrantTo(target, "Hexproof"); break;
            }
        });

        Count(target).Should().Be(applies ? 1 : 0);
    }

    // CR 614.1, 122.6: a replacement of counters applies to the one placement, and a replacement of dying means no ability.
    [Theory]
    [InlineData(Dies, "Doubling Season", 2)]
    [InlineData(Dies, "Solemnity", 0)]
    [InlineData(Attacks, "Doubling Season", 2)]
    [InlineData(Attacks, "Solemnity", 0)]
    [InlineData(EntersOrDies, "Doubling Season", 2)]
    [InlineData(EntersOrDies, "Solemnity", 0)]
    [InlineData(EntersOrAttacks, "Doubling Season", 2)]
    [InlineData(EntersOrAttacks, "Solemnity", 0)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Dies)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Attacks)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = EntersOrDies)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = EntersOrAttacks)]
    public async Task AReplacementOfCounters_AppliesToThePlacement_WhateverTheTrigger(string partition, string replacement, int expected)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        await ScenarioKit.PutReplacement(game, game.Alice, replacement);
        var target = (Creature)game.Place(game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueTargets([target]);
        await Happen(game, game.Alice, game.Bob, partition, Fixture(game.Alice, partition));

        Count(target).Should().Be(expected);
    }

    // CR 614.6, 700.4: a creature exiled in place of dying never died, so the dies half of the line is silent.
    [Theory]
    [InlineData(Dies, 0)]
    [InlineData(EntersOrDies, 1)]
    public async Task ACreatureExiledInsteadOfDying_DoesNotTrigger(string partition, int fired)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var target = (Creature)game.Place(game.Carol, "Hill Giant");
        var added = game.Record<StackObjectAddedEvent>();
        game.Script(game.Alice).QueueTargets([target]);
        var source = await Happen(game, game.Alice, game.Bob, partition == Dies ? Dies : Enters, Fixture(game.Alice, partition));
        if (partition == EntersOrDies)
        {
            game.Script(game.Alice).QueueTargets([target]);
            DiesDrawProof.Kill(game, source);
            await game.ResolveAsync();
        }

        source.Zone.Should().Be(ZoneType.Exile);
        added.Select(e => e.StackObject).OfType<TriggeredAbility>().Where(t => t.TargetRequests.Count == 1).Should().HaveCount(fired);
        Count(target).Should().Be(fired);
    }

    // Plan test 30 (CR 603.3a, 603.10a, 108.4): the ability is its last controller's, not its owner's, and that player chooses.
    [Fact]
    public async Task ACreatureThatDiesUnderAnotherPlayersControl_PutsItsCountersByItsLastController()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var reading = Reader.LinesOf("Guul Draz Mucklord").Single().Reading;
        var put = (EffectDef.PutCounters)PutCountersOnTargetFamily.Frame(reading)!.Effect;
        var target = (Creature)game.Place(game.Alice, "Hill Giant");
        var source = ScenarioKit.Steal(game, game.Bob, game.Alice, "Guul Draz Mucklord");
        source.Controller.Should().BeSameAs(game.Alice);
        game.Script(game.Alice).QueueTargets([target]);
        var controllers = new List<Player?>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility { TargetRequests.Count: 1 } added) controllers.Add(added.Controller);
        });

        DiesDrawProof.Kill(game, source);
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Graveyard);
        controllers.Should().ContainSingle().Which.Should().BeSameAs(game.Alice);
        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle();
        game.Script(game.Bob).TargetRequestsSeen.Should().BeEmpty("its owner never controlled the ability");
        target.Counters.Count(put.Counter).Should().Be(put.Count);
    }

    // Plan test 31 (CR 603.3d): the source dies with the only other creature, so there is no legal target and no ability.
    [Fact]
    public async Task WhenTheSourceDiesWithEveryOtherCreature_TheAbilityHasNoTargetAndIsNotPutOnTheStack()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var bears = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var source = (Permanent)game.Place(game.Alice, Fixture(game.Alice, Dies));
        var added = game.Record<StackObjectAddedEvent>();

        DiesDrawProof.Kill(game, source, bears);
        await game.ResolveAsync();

        added.Select(e => e.StackObject).OfType<TriggeredAbility>().Where(t => t.TargetRequests.Count == 1).Should().BeEmpty();
        game.Services.Stack.Count.Should().Be(0);
        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
        Count(bears).Should().Be(0);
    }

    // Plan test 32 (CR 700.4, 111.7): a creature that is exiled does not die; a token that dies does.
    [Fact]
    public async Task AnExiledCreatureDoesNotDie_ButATokenCopyThatDiesDoes()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var target = (Creature)game.Place(game.Carol, "Hill Giant");
        var original = (Permanent)game.Place(game.Alice, Fixture(game.Alice, Dies));
        var token = TokenFactory.CreateCopies(original, game.Alice, 1, game.Services.Zones).Single();
        var added = game.Record<StackObjectAddedEvent>();
        game.Script(game.Alice).QueueTargets([target]);

        game.Leave(original, ZoneType.Exile);
        await game.ResolveAsync();
        added.Select(e => e.StackObject).OfType<TriggeredAbility>().Where(t => t.TargetRequests.Count == 1).Should().BeEmpty();
        Count(target).Should().Be(0);

        DiesDrawProof.Kill(game, token);
        await game.ResolveAsync();
        added.Select(e => e.StackObject).OfType<TriggeredAbility>().Where(t => t.TargetRequests.Count == 1).Should().ContainSingle()
            .Which.Source.Should().BeSameAs(token);
        Count(target).Should().Be(1);
    }

    // CR 603.2, 508.3a, 603.10a. A different pair uses the same matcher, with no entry trigger.
    [Fact]
    public async Task AttacksOrDies_WatchesTheDeclarationAndTheDepartureOnly()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = (Creature)game.Game.CreateCard(game.Alice, "Grizzly Bears");
        var resolved = 0;
        source.AddAbility(new TriggeredAbility(source, game.Alice, new EitherSelfEvent(SelfEvent.Attacks, SelfEvent.Dies),
            effects: [Effect.WithContext("Count firings", _ => resolved++)]));
        await game.EnterAsync(game.Alice, source);
        await game.ResolveAsync();
        resolved.Should().Be(0);
        source.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Bob)]));
        await game.RunTurnAsync(game.Alice);
        resolved.Should().Be(1);
        DiesDrawProof.Kill(game, source);
        await game.ResolveAsync();
        resolved.Should().Be(2);
    }

    // CR 115.6, 603.3d, 608.2b, 400.7. Declining the target is legal and a returned object is a new one.
    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 1)]
    [InlineData(true, true, 0)]
    public async Task AnOptionalDiesTarget_CanBeDeclinedAndDoesNotFollowABlink(bool choose, bool blink, int counters)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var target = (Creature)game.Place(game.Carol, "Hill Giant");
        var source = (Permanent)game.Place(game.Alice, "Bile-Vial Boggart");
        var script = game.Script(game.Alice);
        script.QueueTargets(choose ? [target] : []);
        DiesDrawProof.Kill(game, source);
        if (blink)
            script.QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>();
                game.Leave(target, ZoneType.Exile);
                game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield);
                return PriorityAction.Pass;
            });
        await game.ResolveAsync();
        var request = script.TargetRequestsSeen.Should().ContainSingle().Which;
        (request.MinTargets, request.MaxTargets).Should().Be((0, 1));
        target.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(counters);
    }

    // CR 508.3a, 510.4, 122.1b. Only another attacker can receive the counter and deal damage twice this combat.
    [Theory]
    [InlineData(false, 10)]
    [InlineData(true, 8)]
    public async Task DoubleStrikeOnAnotherAttacker_AppliesInThisCombat(bool solemnity, int damage)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        if (solemnity) await ScenarioKit.PutReplacement(game, game.Alice, "Solemnity");
        var source = (Creature)game.Place(game.Alice, "Avenging Huntbonder");
        var target = (Creature)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Hill Giant");
        source.ClearSummoningSickness();
        target.ClearSummoningSickness();
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(source, game.Bob), new(target, game.Bob)]));
        script.QueueTargets([target]);
        var before = game.Bob.LifeTotal;
        await game.RunTurnAsync(game.Alice);

        script.TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.Should().Equal(target);
        target.Counters.Count(CounterType.DoubleStrike).Should().Be(solemnity ? 0 : 1);
        game.Bob.LifeTotal.Should().Be(before - damage);
    }

    // CR 608.2b. The target's current power matters again on resolution.
    [Fact]
    public async Task ATargetThatGrowsPastThePowerLimit_GetsNoCounter()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var target = (Creature)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Hill Giant");
        game.Place(game.Bob, "Grizzly Bears");
        var script = game.Script(game.Alice);
        script.QueueTargets([target]);
        await game.EnterAsync(game.Alice, "Haazda Vigilante");
        script.QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>();
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(target, 1, 0));
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();
        script.TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.Should().Equal(target);
        Count(target).Should().Be(0);
    }

    // Plan tests 33 and 34 (CR 508.1m, 508.3a, 508.4, 603.6a): a declared attacker triggers the attack half; a creature put
    // onto the battlefield attacking was never declared, and only its entry triggers.
    [Theory]
    [InlineData(EntersOrAttacks, 1)]
    [InlineData(Attacks, 0)]
    public async Task EntersOrAttacks_TriggersOncePerEvent_AndAnEntryThatAttacksIsOnlyAnEntry(string partition, int entries)
    {
        // A creature that is on the battlefield and attacks: its entry, then its attack.
        using (var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library))
        {
            var target = (Creature)game.Place(game.Carol, "Hill Giant");
            var added = game.Record<StackObjectAddedEvent>();
            if (entries != 0) game.Script(game.Alice).QueueTargets([target]);
            var source = await Happen(game, game.Alice, game.Bob, Enters, Fixture(game.Alice, partition));
            Count(target).Should().Be(entries);
            source.ClearSummoningSickness();
            game.Script(game.Alice).QueueTargets([target]);
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Bob)]));
            await game.RunTurnAsync(game.Alice);

            added.Select(e => e.StackObject).OfType<TriggeredAbility>().Where(t => t.TargetRequests.Count == 1).Should().HaveCount(entries + 1);
            Count(target).Should().Be(entries + 1);
            DiesDrawProof.Kill(game, source);
            await game.ResolveAsync();
            Count(target).Should().Be(entries + 1);
            game.Script(game.Alice).TargetRequestsSeen.Should().HaveCount(entries + 1);
        }

        // The same creature put onto the battlefield attacking has no declaration.
        using (var game = Table.New(Variant.Plain, ScenarioKit.Library))
        {
            var target = (Creature)game.Place(game.Bob, "Hill Giant");
            var other = (Creature)game.Place(game.Alice, "Grizzly Bears");
            other.ClearSummoningSickness();
            var added = game.Record<StackObjectAddedEvent>();
            var entering = (Permanent)game.Place(game.Alice, Fixture(game.Alice, partition), ZoneType.Hand);
            var attacking = false;
            game.Script(game.Alice).QueueTargets([target]);
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(other, game.Bob)]));
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                using var scope = game.Game.EnterScope();
                EntersAttacking.PutAsync(ResolutionContext.Legacy, entering,
                    () => game.Services.Zones.MoveCard(entering, ZoneType.Hand, ZoneType.Battlefield, game.Alice), tapped: true)
                    .AsTask().GetAwaiter().GetResult();
                attacking = entering.IsAttacking();
                return PriorityAction.Pass;
            });
            await game.RunTurnAsync(game.Alice);

            attacking.Should().BeTrue("it joined the combat that was already under way (CR 508.4)");
            var triggers = added.Select(e => e.StackObject).OfType<TriggeredAbility>().Where(t => t.TargetRequests.Count == 1).ToArray();
            triggers.Should().HaveCount(entries);
            if (entries != 0) triggers.Single().Source.Should().BeSameAs(entering);
            Count(target).Should().Be(entries);
        }
    }

    // Plan test 35 (CR 704.5f, 603.6a, 603.10a, 603.3b): a creature that enters and dies at once triggers both halves, and
    // both abilities go on the stack together, the dies one targeting what is left.
    [Fact]
    public async Task ACreatureThatEntersAndDiesToStateBasedActions_TriggersBothHalves()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var bears = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var added = game.Record<StackObjectAddedEvent>();
        var placed = game.Record<CounterAddedEvent>();
        game.Script(game.Alice).QueueTargets([bears]);
        game.Script(game.Alice).QueueTargets([bears]);

        var source = (Permanent)await game.EnterAsync(game.Alice, Fixture(game.Alice, EntersOrDies, power: 1, toughness: 0));
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Graveyard);
        added.Select(e => e.StackObject).OfType<TriggeredAbility>().Where(t => t.TargetRequests.Count == 1).Should().HaveCount(2);
        placed.Should().HaveCount(2);
        Count(bears).Should().Be(2);
    }

    // Plan test 37 (CR 603.2, 603.6a): the words say "this creature": another's entry, attack or death is not the line's.
    [Theory]
    [InlineData(EntersOrAttacks)]
    [InlineData(EntersOrDies)]
    [InlineData(Dies)]
    [InlineData(Attacks)]
    public async Task AnotherCreaturesEvents_DoNotTriggerTheLine(string partition)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var target = (Creature)game.Place(game.Carol, "Hill Giant");
        var source = (Permanent)game.Place(game.Alice, Fixture(game.Alice, partition));
        source.ClearSummoningSickness();
        var other = (Creature)game.Place(game.Alice, "Grizzly Bears");
        other.ClearSummoningSickness();
        var added = game.Record<StackObjectAddedEvent>();
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(other, game.Bob)]));
        await game.EnterAsync(game.Alice, "Grizzly Bears");
        await game.RunTurnAsync(game.Alice);
        DiesDrawProof.Kill(game, other);
        await game.ResolveAsync();

        added.Select(e => e.StackObject).OfType<TriggeredAbility>().Where(t => t.TargetRequests.Count == 1).Should().BeEmpty();
        Count(target).Should().Be(0);
        source.Zone.Should().Be(ZoneType.Battlefield);
    }

    // Plan test 36 (CR 122.1b, 614.17): a keyword counter gives the keyword, a second is one more counter, and Solemnity stops them.
    [Theory]
    [InlineData("flying", 1, false)]
    [InlineData("first strike", 2, false)]
    [InlineData("double strike", 1, false)]
    [InlineData("flying", 1, true)]
    public async Task AKeywordCounter_GivesItsKeyword_AndSolemnityStopsIt(string kind, int count, bool solemnity)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        if (solemnity) await ScenarioKit.PutReplacement(game, game.Alice, "Solemnity");
        var target = (Creature)game.Place(game.Alice, "Hill Giant");
        var counter = PutCountersEffectFamily.CounterOf(kind)!;
        var placed = game.Record<CounterAddedEvent>();
        game.Script(game.Alice).QueueTargets([target]);
        await Happen(game, game.Alice, game.Bob, Dies, Fixture(game.Alice, Dies, kind: kind, count: count));
        target.Counters.Count(counter).Should().Be(solemnity ? 0 : count);
        CombatAbilities.HasKeyword(target, counter.Name).Should().Be(!solemnity);
        game.Script(game.Alice).QueueTargets([target]);
        var again = (Permanent)game.Place(game.Alice, Fixture(game.Alice, Dies, kind: kind, count: count));
        DiesDrawProof.Kill(game, again);
        await game.ResolveAsync();

        var keyword = counter.Name;
        PutCountersEffectFamily.IsKeyword(counter).Should().BeTrue();
        target.Counters.Count(counter).Should().Be(solemnity ? 0 : 2 * count, "each placement is its own, and a second keyword counter is one more counter");
        CombatAbilities.HasKeyword(target, keyword).Should().Be(!solemnity);
        placed.Should().HaveCount(solemnity ? 0 : 2);
    }
}
