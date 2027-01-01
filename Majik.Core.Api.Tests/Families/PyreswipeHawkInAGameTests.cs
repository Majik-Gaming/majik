using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed partial class PyreswipeHawkInAGameTests(ITestOutputHelper output)
{
    private const string Hawk = "Pyreswipe Hawk";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string AttackPartition = ArtifactManaValueAttackPartition.Name;
    private const string ExpendPartition = ExpendArtifactControlPartition.Name;

    public static TheoryData<LineReading> AttackReadings() => TriggeredPartitionGame.Readings(AttackPartition);
    public static TheoryData<LineReading> ExpendReadings() => TriggeredPartitionGame.Readings(ExpendPartition);

    [Theory]
    [MemberData(nameof(AttackReadings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = AttackPartition)]
    public Task TheAttackReadingUsesTheGreatestArtifactManaValue(LineReading reading) => VerifyReading(reading);

    [Theory]
    [MemberData(nameof(ExpendReadings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = ExpendPartition)]
    public Task TheExpendReadingTakesOneOptionalArtifact(LineReading reading) => VerifyReading(reading);

    private static async Task VerifyReading(LineReading reading)
    {
        var proof = ProofRunner.For(new TriggeredLineProof());
        await proof.Baseline(reading);
        Assert.True(await proof.KillsLineRemoval(reading));
        foreach (var mutation in proof.Mutations(reading).Cast<LineReading>())
            Assert.True(await proof.Kills(reading, mutation), mutation.Parameters);
    }

    private Task Sweep(string partition, Variant variant) =>
        new TriggeredLineProof().Sweep(partition, variant, TriggeredLineProofTests.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = AttackPartition)]
    [ProvesFamily(Family, Scenario.Copy, Partition = ExpendPartition)]
    public async Task ACopyUsesItsOwnAttackAndControlsItsOwnPrize()
    {
        await Sweep(AttackPartition, Variant.Copy);
        await Sweep(ExpendPartition, Variant.Copy);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = AttackPartition)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = ExpendPartition)]
    public async Task TheThirdSeatUsesItsOwnArtifactsAndSpellPayments()
    {
        await Sweep(AttackPartition, Variant.ThreeSeats);
        await Sweep(ExpendPartition, Variant.ThreeSeats);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = AttackPartition)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = ExpendPartition)]
    public async Task AStolenHawkUsesItsNewControllersArtifactsAndSpellPayments()
    {
        await Sweep(AttackPartition, Variant.ControlChange);
        await Sweep(ExpendPartition, Variant.ControlChange);
    }

    [Fact]
    public async Task ThePrintedAttackUsesCurrentArtifactTypesAndFreezesTheValueAfterResolving()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        var source = Table.Of(game).Put(Hawk);
        var stone = game.Place(you, "Mind Stone");
        var creature = (Permanent)game.Place(you, "Colossal Dreadmaw");
        var opponentArtifact = game.Place(game.Bob, "Darksteel Colossus");
        var libraryArtifact = game.Place(you, "Wurmcoil Engine", ZoneType.Library);
        Assert.Equal(11, ((Permanent)opponentArtifact).GetEffectiveManaValue());

        var type = TypeEffects.AddType(creature, CardType.Artifact);
        await VerifyAttack(game, you, source, expectedPower: 10, respond: () =>
        {
            Assert.Equal(4, source.GetEffectivePower());
            Assert.False(CurrentCharacteristics.HasType(creature, CardType.Artifact));
            game.Services.Effects.Register(type);
            Assert.Equal(6, creature.GetEffectiveManaValue());
        }, after: () =>
        {
            game.Services.Effects.Unregister(type);
            Assert.Equal(10, source.GetEffectivePower());
            Assert.Equal(ZoneType.Library, libraryArtifact.Zone);
        });
        Assert.Equal(4, source.GetEffectivePower());
        Assert.Same(you, stone.Controller);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEmptySelectionOrAZeroManaValueArtifactGivesNoBonus(bool hasArtifact)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Hawk);
        if (hasArtifact) game.Place(game.Alice, "Ornithopter");
        game.Place(game.Bob, "Darksteel Colossus");
        await VerifyAttack(game, game.Alice, source, expectedPower: 4);
    }

    [Fact]
    public async Task AnnouncedXUsedToCastAnArtifactDoesNotRaiseItsPermanentManaValue()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        var source = Table.Of(game).Put(Hawk);
        var ballista = game.Place(you, "Walking Ballista", ZoneType.Hand);
        game.Script(you).QueueTargets([]);
        await ScenarioKit.CastForX(game, you, ballista, 3, "6");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, ballista.Zone);
        Assert.Equal(0, ((Permanent)ballista).GetEffectiveManaValue());
        game.Place(you, "Mind Stone");
        await VerifyAttack(game, you, source, expectedPower: 6);
    }

    [Fact]
    public async Task ASpellCastForZeroWithAffinityKeepsItsPrintedArtifactManaValue()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        var source = Table.Of(game).Put(Hawk);
        foreach (var card in new[] { "Ornithopter", "Ornithopter", "Memnite", "Memnite" })
            game.Place(you, card);
        var frog = (Permanent)game.Place(you, "Frogmite", ZoneType.Hand);

        Assert.True(await game.CastAsync(you, frog));
        Assert.Equal(0, you.ManaSpentOnSpellsThisTurn);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, frog.Zone);
        Assert.Equal(4, frog.GetEffectiveManaValue());
        await VerifyAttack(game, you, source, expectedPower: 8);
    }

    [Fact]
    public async Task ChangingControlWhileTheAttackWaitsDoesNotChangeWhoItsYouRefersTo()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Hawk);
        game.Place(game.Alice, "Mind Stone");
        game.Place(game.Bob, "Wurmcoil Engine");
        await VerifyAttack(game, game.Alice, source, expectedPower: 6,
            respond: () => source.ChangeController(game.Bob));
        Assert.Same(game.Bob, source.Controller);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = AttackPartition)]
    public async Task TheOriginalAttackCannotPumpTheReturnedHawk()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Hawk);
        game.Place(game.Alice, "Wurmcoil Engine");
        var old = source.Ref;
        await VerifyAttack(game, game.Alice, source, expectedPower: 4, respond: () =>
        {
            game.Leave(source, ZoneType.Exile);
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            Assert.NotEqual(old, source.Ref);
        });
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = AttackPartition)]
    public async Task AReplacedArtifactEntryIsAbsentFromTheResolvingAttackBonus()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Hawk);
        var proposed = game.Place(game.Alice, "Wurmcoil Engine", ZoneType.Hand);
        game.Place(game.Alice, "Mind Stone");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, proposed) && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { ToZone = ZoneType.Exile }));
        await game.EnterAsync(game.Alice, proposed);
        Assert.Equal(ZoneType.Exile, proposed.Zone);
        await VerifyAttack(game, game.Alice, source, expectedPower: 6);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = ExpendPartition)]
    public async Task ExpendCannotUseANewIncarnationOrRestartAfterLosingTheSourceBeforeResolution()
    {
        foreach (var blink in new[] { false, true })
        {
            using var game = Table.New(deck: ScenarioKit.Library);
            var you = game.Alice;
            var source = Table.Of(game).Put(Hawk);
            var target = game.Place(game.Bob, "Mind Stone");
            await SpendFive(game, you);
            game.Script(you).QueueTargets([target]);
            await CastCrossingSpell(game, you);
            await Announce(game, you);
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Equal(source.Ref, firing.SourceObject);

            if (blink)
            {
                game.Leave(source, ZoneType.Exile);
                game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, you);
                Assert.NotEqual(source.Ref, firing.SourceObject);
            }
            else
            {
                source.ChangeController(game.Bob);
                source.ChangeController(you);
                Assert.Equal(source.Ref, firing.SourceObject);
            }

            await game.ResolveAsync();
            Assert.Same(game.Bob, target.Controller);
        }
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = ExpendPartition)]
    public async Task ATargetDivertedToExileBeforeResolutionIsNoLongerAChoice()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Hawk);
        var target = game.Place(game.Bob, "Mind Stone");
        var other = game.Place(game.Bob, "Darksteel Ingot");
        await SpendFive(game, game.Alice);
        game.Script(game.Alice).QueueTargets([target]);
        await CastCrossingSpell(game, game.Alice);
        await Announce(game, game.Alice);
        Assert.Equal(source.Ref, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).SourceObject);

        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, target) && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = ZoneType.Exile }));
        game.Leave(target, ZoneType.Graveyard);
        Assert.Equal(ZoneType.Exile, target.Zone);
        await game.ResolveAsync();

        Assert.Same(game.Bob, other.Controller);
        Assert.Equal(ZoneType.Exile, target.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSoleTargetIsRecheckedForItsOriginalArtifactObject(bool blink)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        Table.Of(game).Put(Hawk);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var animating = TypeEffects.AddType(target, CardType.Artifact);
        game.Services.Effects.Register(animating);
        await SpendFive(game, game.Alice);
        game.Script(game.Alice).QueueTargets([target]);
        await CastCrossingSpell(game, game.Alice);
        await Announce(game, game.Alice);
        Assert.Same(target, Assert.Single(Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).ChosenTargets[0]));

        if (blink)
        {
            var old = target.Ref;
            game.Leave(target, ZoneType.Exile);
            game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
            game.Services.Effects.Register(TypeEffects.AddType(target, CardType.Artifact));
            Assert.NotEqual(old, target.Ref);
        }
        else game.Services.Effects.Unregister(animating);

        await game.ResolveAsync();
        Assert.Same(game.Bob, target.Controller);
        Assert.True(game.Services.Stack.IsEmpty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExpendAllowsZeroTargetsWithOrWithoutArtifacts(bool candidate)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Hawk);
        var target = game.Place(game.Bob, candidate ? "Mind Stone" : "Grizzly Bears");
        await SpendFive(game, game.Alice);
        game.Script(game.Alice).OtherTargets = prompt =>
        {
            Assert.Equal((0, 1), (prompt.MinTargets, prompt.MaxTargets));
            Assert.Equal(candidate ? new object[] { target } : [], prompt.LegalCandidates);
            return [];
        };
        await CastCrossingSpell(game, game.Alice);
        await Announce(game, game.Alice);
        var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Equal(source.Ref, firing.SourceObject);
        Assert.Empty(firing.ChosenTargets.SelectMany(slot => slot));
        await game.ResolveAsync();
        Assert.Same(game.Bob, target.Controller);
    }

    [Fact]
    public async Task OnlySpellManaCrossesSixOncePerTurnAndAnOpponentsPaymentsAreSeparate()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var you = game.Alice;
        game.Place(you, Hawk);
        var first = game.Place(game.Bob, "Mind Stone");
        var second = game.Place(game.Carol, "Darksteel Ingot");
        await SpendFive(game, you);

        var rootwalla = game.Place(you, "Rootwalla");
        game.AddMana(you, "1G");
        Assert.True(await game.ActivateAsync(you, Assert.Single(rootwalla.Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Equal(5, you.ManaSpentOnSpellsThisTurn);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);

        await ScenarioKit.Cast(game, game.Carol, "Flame Lash", "3R", game.Bob);
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Carol, "Lightning Strike", "1R", game.Bob);
        Assert.Equal(6, game.Carol.ManaSpentOnSpellsThisTurn);
        Assert.Equal(5, you.ManaSpentOnSpellsThisTurn);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();

        game.Script(you).QueueTargets([first]);
        await CastCrossingSpell(game, you);
        await game.ResolveAsync();
        Assert.Same(you, first.Controller);
        await ScenarioKit.Cast(game, you, "Colossal Dreadmaw", "4GG");
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();
        Assert.Same(game.Carol, second.Controller);

        var next = game.Place(you, "Colossal Dreadmaw", ZoneType.Hand);
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.AddMana(you, "4GG");
            return new PriorityAction.CastSpell(next, []);
        });
        game.Script(you).QueueTargets([second]);
        await game.RunTurnAsync(you, 2);
        Assert.Same(you, second.Controller);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStrictCommanderGameCastsTheHawkAndTakesAnArtifactWithItsSixthMana(int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn([Hawk], EmbeddedCardRepository.Shared, seats));
        var seat = new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Bello, Bard of the Brambles"]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null,
            dave: seats == 4 ? seat : null, format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        game.SetTurn(you);
        var source = Assert.IsAssignableFrom<Permanent>(await ScenarioKit.Cast(game, you, Hawk, "3RR"));
        await game.ResolveAsync();

        var target = game.Place(game.Alice, "Mind Stone");
        game.Script(you).QueueTargets([target]);
        await CastCrossingSpell(game, you);
        await game.ResolveAsync();
        Assert.Same(you, target.Controller);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(2, source.Abilities.OfType<TriggeredAbility>().Count());
        await VerifyAttack(game, you, source, expectedPower: 6);
    }

    private static async Task VerifyAttackReading(TestGame game, Player you, Permanent source)
    {
        game.Place(you, "Mind Stone");
        game.Place(you, "Wurmcoil Engine");
        game.Place(game.Players.First(player => player != you), "Darksteel Colossus");
        await VerifyAttack(game, you, source, expectedPower: 10);
    }

    [Fact]
    public async Task TheGreatestArtifactManaValueCanRaiseBothStats()
    {
        const string line = "Whenever this creature attacks, it gets +X/+X until end of turn, where X is the greatest mana value among artifacts you control.";
        var row = new CardEntity { Name = Hawk, TypeLine = "Creature", OracleText = line };
        var reading = Assert.IsType<LineReading>(new TriggeredLineFamily().Read(row, line));
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        var definition = CardDefinition.Creature(Hawk, "", 4, 4).WithAbility(TriggeredLineFamily.Frame(reading)!);
        var source = game.Place(you, (Permanent)DefinitionBuild.Build(definition.Build(), you));
        source.ClearSummoningSickness();
        game.Place(you, "Mind Stone");
        game.Place(you, "Wurmcoil Engine");
        game.Place(game.Bob, "Darksteel Colossus");

        await VerifyAttack(game, you, source, expectedPower: 10, expectedToughness: 10);
    }

    private static async Task VerifyAttack(TestGame game, Player you, Permanent source, int expectedPower,
        Action? respond = null, Action? after = null, int expectedToughness = 4)
    {
        var foe = game.Players.First(player => player != you);
        var attacks = game.Record<CreatureAttacksEvent>();
        var fired = false;
        var resolved = false;
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is not TriggeredAbility trigger || !ReferenceEquals(trigger.Source, source)) return;
            Assert.False(resolved);
            resolved = true;
            Assert.Equal((expectedPower, expectedToughness), (source.GetEffectivePower(), source.GetEffectiveToughness()));
            after?.Invoke();
        });
        game.Script(you).QueueAttackers(new CombatPlan([new(source, foe)]));
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var trigger = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll()));
            Assert.Same(source, trigger.Source);
            Assert.Equal(source.Ref, trigger.SourceObject);
            Assert.Same(you, trigger.Controller);
            fired = true;
            respond?.Invoke();
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        Assert.True(fired && resolved);
        Assert.Same(source, Assert.Single(attacks).Attacker);
        Assert.Equal(4, source.GetEffectivePower());
    }

    private static async Task VerifyExpendReading(TestGame game, Player you, Permanent source)
    {
        var foe = game.Players.First(player => player != you);
        var target = game.Place(foe, "Mind Stone");
        var otherArtifact = game.Place(you, "Darksteel Ingot");
        var creature = game.Place(foe, "Grizzly Bears");
        await SpendFive(game, you);
        var offers = 0;
        game.Script(you).OtherTargets = prompt =>
        {
            offers++;
            Assert.Equal((0, 1), (prompt.MinTargets, prompt.MaxTargets));
            Assert.Equivalent(new object[] { target, otherArtifact }, prompt.LegalCandidates, strict: true);
            return [target];
        };

        await CastCrossingSpell(game, you);
        Assert.Equal(6, you.ManaSpentOnSpellsThisTurn);
        var waiting = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.Equal(source.Ref, waiting.SourceObject);
        Assert.Same(you, waiting.Controller);
        Assert.Same(foe, target.Controller);
        await game.ResolveAsync();
        Assert.Equal(1, offers);
        Assert.Same(you, target.Controller);
        Assert.Same(foe, creature.Controller);
        await game.RunTurnAsync(you);
        Assert.Same(you, target.Controller);

        source.ChangeController(foe);
        Assert.Same(foe, target.Controller);
        source.ChangeController(you);
        Assert.Same(foe, target.Controller);
    }

    private static async Task SpendFive(TestGame game, Player you)
    {
        game.SetTurn(you);
        await ScenarioKit.Cast(game, you, "Stormbreath Dragon", "3RR");
        Assert.Equal(5, you.ManaSpentOnSpellsThisTurn);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();
    }

    private static Task<Card> CastCrossingSpell(TestGame game, Player you) =>
        ScenarioKit.Cast(game, you, "Universal Automaton", "1");

    private static async Task Announce(TestGame game, Player active)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(active,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context(active));
    }

    private static Permanent Fixture(TestGame game, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature("Fixture Hawk", "", 4, 4).WithKeyword("Haste");
        if (frame is not null) definition.WithAbility(frame);
        return game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
    }

    private sealed class AttackGame : TriggeredPartitionGame
    {
        internal override string Id => AttackPartition;
        internal override Task Play(TestGame game, TriggeredAbilityDef? frame) =>
            VerifyAttackReading(game, game.Alice, Fixture(game, frame));
        internal override Task PlayCard(TestGame game, Table table, string card) =>
            VerifyAttackReading(game, table.You, table.Put(card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("+X/+0", "+X/+X", StringComparison.Ordinal);
            yield return line.Replace("greatest", "least", StringComparison.Ordinal);
            yield return line.Replace("artifacts", "creatures", StringComparison.Ordinal);
            yield return line.Replace("you control", "an opponent controls", StringComparison.Ordinal);
        }
    }

    private sealed class ExpendGame : TriggeredPartitionGame
    {
        internal override string Id => ExpendPartition;
        internal override Task Play(TestGame game, TriggeredAbilityDef? frame) =>
            VerifyExpendReading(game, game.Alice, Fixture(game, frame));
        internal override Task PlayCard(TestGame game, Table table, string card) =>
            VerifyExpendReading(game, table.You, table.Put(card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("expend 6", "expend 7", StringComparison.Ordinal);
            yield return line.Replace("up to one target artifact", "target artifact", StringComparison.Ordinal);
            yield return line.Replace("target artifact", "target creature", StringComparison.Ordinal);
            yield return line.Replace("for as long as you control ~", "until end of turn", StringComparison.Ordinal);
        }
    }
}
