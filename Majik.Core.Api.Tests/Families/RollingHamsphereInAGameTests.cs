using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(VehicleSubtypeCountBonusFamily.FamilyName)]
public sealed partial class RollingHamsphereInAGameTests
{
    private const string Hamsphere = "Rolling Hamsphere";
    private const string Bello = "Bello, Bard of the Brambles";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = AttackSubtypeTokenDamagePartition.Name;
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => card.Name == Hamsphere;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EveryReadingMakesTheTokensBeforeCountingTheDamage(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Fact]
    public async Task ChangesToTheCountTargetAndOrderFailTheAttackProof()
    {
        var line = Assert.Single(FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(Hamsphere));
        var runner = ProofRunner.For(new TriggeredLineProof());
        await runner.Baseline(line.Reading);
        Assert.True(await runner.KillsLineRemoval(line.Reading));
        var mutants = runner.Mutations(line.Reading).Cast<LineReading>().ToArray();
        Assert.Contains(mutants, mutant => TriggeredLineProof.Line(mutant).Contains("two 1/1", StringComparison.Ordinal));
        foreach (var mutant in mutants)
            Assert.True(await runner.Kills(line.Reading, mutant), mutant.Parameters);
    }

    private sealed class Game : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Vehicle("Attack fixture", "{7}", 4, 4).WithSubtype(CardSubtype.Vehicle).WithCrew(3);
            if (frame is not null) definition.WithAbility(frame);
            return Verify(game, (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice)), game.Bob);
        }

        internal override Task PlayCard(TestGame game, Table table, string card) => Verify(game, table.Put(card), table.Foe);

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("three 1/1", "two 1/1", StringComparison.Ordinal);
            yield return line.Replace("1/1 red", "1/1 green", StringComparison.Ordinal);
            yield return line.Replace("number of Hamsters", "number of Squirrels", StringComparison.Ordinal);
            yield return line.Replace("you control", "your opponents control", StringComparison.Ordinal);
            yield return line.Replace("any target", "target opponent", StringComparison.Ordinal);
            yield return line.Replace("^ then it deals", "^ and it deals", StringComparison.Ordinal);
        }
    }

    private static async Task Verify(TestGame game, Permanent source, Player defender)
    {
        var controller = source.Controller!;
        SeedHamster(game, controller);
        var damage = game.Record<DamageDealtEvent>();
        await Attack(game, source, defender, defender);
        Assert.Equal(4, Hamsters(controller).Length);
        var hit = Assert.Single(damage, e => e.DamageType == DamageType.Ability);
        Assert.Same(source, hit.SourceCard);
        Assert.Same(defender, hit.TargetPlayer);
        Assert.Equal(4, hit.Amount);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StrictCommanderBelloAnimatesTheVehicleAndDrawsOnlyForItsCombatDamage(int seats)
    {
        CardPlayability.RefusedIn([Bello, Hamsphere], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"], Commanders: [Bello]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        var defender = game.Alice;
        var target = seats == 4 ? game.Bob : defender;
        game.SetTurn(you);
        game.AddMana(you, "1RG");
        (await game.CastAsync(you, game.CommandersOf(you).Single())).Should().BeTrue();
        await game.ResolveAsync();
        var source = (Permanent)game.Place(you, Hamsphere, ZoneType.Hand);
        game.AddMana(you, "7");
        (await game.CastAsync(you, source)).Should().BeTrue();
        await game.ResolveAsync();
        SeedHamster(game, you);
        SeedHamster(game, defender);
        CountersService.Add(source, CounterType.PlusOnePlusOne);
        source.HasEffectiveKeyword("Haste").Should().BeTrue();
        source.HasEffectiveKeyword("Indestructible").Should().BeTrue();
        source.GetEffectiveSubtypes().Should().BeEquivalentTo([CardSubtype.Vehicle, CardSubtype.Elemental]);
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((6, 6));

        var hits = RecordAllDamage(game);
        var library = you.Zones.Library.Count;
        await Attack(game, source, defender, target, crew: false, respond: _ =>
        {
            hits.Should().BeEmpty();
            you.Zones.Library.Count.Should().Be(library - 1, "only the turn draw has occurred");
            (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((6, 6));
        });

        hits.Select(hit => (hit.DamageType, hit.Amount, hit.TargetPlayer)).Should().Equal(
            (DamageType.Ability, 4, target), (DamageType.Combat, 9, defender));
        you.Zones.Library.Count.Should().Be(library - 2, "the combat draw is the only additional draw");
        Assert.Equal(4, Hamsters(you).Length);
    }

    [Fact]
    public async Task TheCrewAndBonusUseCurrentLayeredSubtypeAndController()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Hamsphere);
        var kindred = KindredHamster(game, game.Alice);
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var opponent = SeedHamster(game, game.Bob);
        Assert.False(source.IsEffectivelyCreature());
        Assert.False(await game.ActivateAsync(game.Alice, Crew(source)), "two power is not enough and a kindred artifact cannot crew");
        var third = (Permanent)game.Place(game.Alice, "Memnite");
        Assert.True(await game.ActivateAsync(game.Alice, Crew(source)));
        Assert.True(creature.IsTapped && third.IsTapped);
        await game.ResolveAsync();
        Assert.True(source.IsEffectivelyCreature());
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((5, 5));
        game.Services.Effects.Register(TypeEffects.AddSubtype(creature, CardSubtype.Hamster));
        Assert.Equal(6, source.GetEffectivePower());
        game.Services.Effects.Register(ControlEffects.Gain(opponent, game.Alice));
        Assert.Equal(7, source.GetEffectivePower());
        game.Leave(kindred, ZoneType.Exile);
        Assert.Equal(6, source.GetEffectivePower());
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
        Assert.Equal(4, source.GetEffectivePower());
        game.Services.Effects.ExpireEndOfTurn();
        Assert.False(source.IsEffectivelyCreature());
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheThirdSeatCountsOnlyItsOwnEffectiveHamsters()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Carol, Hamsphere);
        KindredHamster(game, game.Carol);
        var changeling = (Permanent)game.Place(game.Carol, "Universal Automaton");
        changeling.GetEffectiveSubtypes().Should().Contain(CardSubtype.Hamster);
        SeedHamster(game, game.Alice);
        SeedHamster(game, game.Bob);
        var hits = game.Record<DamageDealtEvent>();
        await Attack(game, source, game.Alice, game.Bob);
        Assert.Equal(5, Assert.Single(hits, hit => hit.DamageType == DamageType.Ability).Amount);
        Assert.Equal(15, game.Bob.LifeTotal);
        Assert.Equal(11, game.Alice.LifeTotal);
        Assert.Equal(5, Hamsters(game.Carol).Length);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task OnceStackedTheFiringKeepsItsControllerWhenTheVehicleChangesControl()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Bob, Hamsphere);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        SeedHamster(game, game.Alice);
        SeedHamster(game, game.Bob);
        var awaited = game.Record<DamageDealtEvent>();
        await Attack(game, source, game.Bob, game.Carol, respond: firing =>
        {
            Assert.Same(game.Alice, firing.Controller);
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        });
        Assert.Same(game.Bob, source.Controller);
        Assert.Equal(4, Hamsters(game.Alice).Length);
        Assert.Single(Hamsters(game.Bob));
        var hit = Assert.Single(awaited);
        Assert.Same(source, hit.SourceCard);
        Assert.Same(game.Carol, hit.TargetPlayer);
        Assert.Equal(4, hit.Amount);
        Assert.Equal(DamageType.Ability, hit.DamageType);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ADepartedAttackerStillDealsTheAbilityDamageAfterTheTokensEnter()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Hamsphere);
        SeedHamster(game, game.Alice);
        var hits = game.Record<DamageDealtEvent>();
        await Attack(game, source, game.Bob, game.Carol, respond: _ => game.Leave(source, ZoneType.Exile));

        Assert.Equal(ZoneType.Exile, source.Zone);
        Assert.Equal(4, Hamsters(game.Alice).Length);
        var hit = Assert.Single(hits);
        Assert.Same(source, hit.SourceCard);
        Assert.Same(game.Carol, hit.TargetPlayer);
        Assert.Equal(4, hit.Amount);
        Assert.Equal(DamageType.Ability, hit.DamageType);
    }

    [Fact]
    public async Task AnIllegalSoleTargetStopsTheEntireFiringAndMakesNoTokens()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Hamsphere);
        var oldTarget = (Permanent)game.Place(game.Bob, "Hill Giant");
        var reference = oldTarget.Ref;
        var hits = game.Record<DamageDealtEvent>();
        await Attack(game, source, game.Bob, oldTarget, respond: _ =>
        {
            game.Leave(oldTarget, ZoneType.Exile);
            game.Services.Zones.MoveCard(oldTarget, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        });
        Assert.NotEqual(reference, oldTarget.Ref);
        Assert.Empty(Hamsters(game.Alice));
        Assert.Equal(0, oldTarget.MarkedDamage);
        Assert.Empty(hits);
        Assert.Equal(16, game.Bob.LifeTotal);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task TheWholeDoubledCohortIsPresentBeforeDamageAndPrevention()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Hamsphere);
        SeedHamster(game, game.Alice);
        game.Place(game.Alice, "Parallel Lives");
        var shield = new PreventNextNDamageToAnyTargetShield(2);
        game.Services.Replacements.Register(shield);
        var visibleCounts = new List<int>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true } token
                && token.GetEffectiveSubtypes().Contains(CardSubtype.Hamster))
                visibleCounts.Add(Hamsters(game.Alice).Length);
        });
        var hits = RecordAllDamage(game);
        await Attack(game, source, game.Bob, game.Carol);
        visibleCounts.Should().Equal(7, 7, 7, 7, 7, 7);
        Hamsters(game.Alice).Should().AllSatisfy(token =>
        {
            Assert.True(token.IsToken);
            Assert.Equal("Hamster Token", token.Name);
            token.GetEffectiveColors().Should().Equal(ManaColor.Red);
            (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be((1, 1));
        });
        Assert.Equal(0, shield.RemainingPool);
        hits.Select(hit => (hit.DamageType, hit.Amount)).Should().Equal((DamageType.Ability, 5), (DamageType.Combat, 11));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyAndItsStackedForkKeepTheirOwnSourceTargetAndHamsters()
    {
        using var game = new TestGame(carol: new());
        var original = (Permanent)game.Place(game.Bob, Hamsphere);
        var copy = Assert.Single(TokenFactory.CreateCopies(original, game.Alice));
        SeedHamster(game, game.Alice);
        SandboxGame? fork = null;
        await Attack(game, copy, game.Bob, game.Carol, respond: firing =>
        {
            Assert.Same(copy, firing.Source);
            fork = SandboxGame.From(game.Players, new GameRandom(6487), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            Assert.True(fork.State.IsComplete);
        });
        Assert.NotNull(fork);
        var own = fork.State.PlayerFor(game.Alice);
        var target = fork.State.PlayerFor(game.Carol);
        var forkedSource = fork.State.CardMap[copy.InstanceId];
        var forked = Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top);
        Assert.Same(forkedSource, forked.Source);
        Assert.Same(target, Assert.Single(Assert.Single(forked.ChosenTargets)));
        Assert.Single(Hamsters(own));
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(4, Hamsters(own).Length);
        Assert.Equal(16, target.LifeTotal);
        Assert.Equal(16, game.Carol.LifeTotal);
        Assert.Empty(Hamsters(game.Bob));
    }

    private static async Task Attack(TestGame game, Permanent source, Player defender, object target,
        bool crew = true, Action<TriggeredAbility>? respond = null)
    {
        var you = source.Controller!;
        var script = game.Script(you);
        if (you.Zones.Library.Count == 0) game.Place(you, "Forest", ZoneType.Library);
        if (crew)
        {
            game.Place(you, "Craw Wurm");
            script.QueuePriorityAt(StepStateType.BeginningOfCombat, _ => new PriorityAction.ActivateAbility(Crew(source), []));
        }
        script.QueueAttackers(new CombatPlan([new(source, defender)]));
        script.QueueTargets([target]);
        var announced = false;
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            announced = true;
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Same(source, firing.Source);
            Assert.Same(you, firing.Controller);
            Assert.Same(target, Assert.Single(Assert.Single(firing.ChosenTargets)));
            Assert.Contains(target, Assert.Single(script.TargetRequestsSeen).LegalCandidates);
            respond?.Invoke(firing);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        Assert.True(announced);
    }

    private static ActivatedAbility Crew(Permanent source) =>
        Assert.Single(source.Abilities.OfType<ActivatedAbility>(), ability => ability.Label == "Crew 3");

    private static List<DamageDealtEvent> RecordAllDamage(TestGame game)
    {
        var hits = game.Record<DamageDealtEvent>();
        game.Services.EventBus.Subscribe<CombatDamageDealtEvent>(hits.Add);
        return hits;
    }

    private static Permanent SeedHamster(TestGame game, Player controller) => TokenFactory.CreateOnBattlefield(
        new TokenFactory.TokenSpec("Hamster Token", 1, 1, [CardSubtype.Hamster], Colors: [ManaColor.Red]), controller, game.Services.Zones);

    private static Permanent KindredHamster(TestGame game, Player controller)
    {
        var definition = CardDefinition.Artifact("Kindred Hamster", "").WithType(CardType.Kindred).WithSubtype(CardSubtype.Hamster);
        return (Permanent)game.Place(controller, DefinitionBuild.Build(definition.Build(), controller));
    }

    private static Permanent[] Hamsters(Player controller) => controller.Zones.Battlefield.CardsView.OfType<Permanent>()
        .Where(card => card.GetEffectiveSubtypes().Contains(CardSubtype.Hamster)).ToArray();
}
