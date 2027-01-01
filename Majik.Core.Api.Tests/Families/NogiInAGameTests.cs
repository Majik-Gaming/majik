using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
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
public sealed partial class NogiInAGameTests
{
    internal const string Nogi = "Nogi, Draco-Zealot";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = InterveningAttackFormPartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EveryReadingUsesItsPrintedAttackCondition(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Fact]
    public async Task TheAuditRejectsChangedInterveningAttackForms()
    {
        var original = Assert.Single(FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(Nogi)).Reading;
        var runner = ProofRunner.For(new TriggeredLineProof());
        var mutants = runner.Mutations(original).Cast<LineReading>().ToArray();
        mutants.Should().HaveCount(11);
        foreach (var mutant in mutants)
            (await runner.Kills(original, mutant)).Should().BeTrue(mutant.Parameters);
    }

    private sealed class Game : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame) => Baseline(game, frame);

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            Verify(game, table.You, table.Foe, table.Put(card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("three or more", "two or more", StringComparison.Ordinal);
            yield return line.Replace("more Dragons", "more Kobolds", StringComparison.Ordinal);
            yield return line.Replace("becomes a Dragon", "becomes a Bird", StringComparison.Ordinal);
            yield return line.Replace("5/5", "5/6", StringComparison.Ordinal);
            yield return line.Replace("gains flying", "gains haste", StringComparison.Ordinal);
            yield return line.Replace("until end of turn", "until end of combat", StringComparison.Ordinal);
        }
    }

    internal static Task Baseline(TestGame game, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature("Form fixture", "", 3, 3).WithSubtypes(CardSubtype.Kobold, CardSubtype.Shaman);
        if (frame is not null) definition.WithAbility(frame);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        return Verify(game, game.Alice, game.Bob, source);
    }

    internal static async Task Verify(TestGame game, Player you, Player defender, Permanent source)
    {
        Dragons(game, you, 3);
        await Attack(game, you, defender, source, fires: true, transforms: true);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADeckBuiltNogiDiscountsTheExactDragonManaThenTransforms(int seats)
    {
        CardPlayability.RefusedIn([Nogi], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, playersGame: true);
        var you = game.Players[^1];
        game.SetTurn(you);
        var source = (Permanent)game.Place(you, Nogi, ZoneType.Hand);
        game.AddMana(you, "1RR");
        (await game.CastAsync(you, source)).Should().BeTrue();
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeTrue();
        source.GetEffectiveColors().Should().BeEquivalentTo([ManaColor.Red]);
        source.GetEffectiveSubtypes().Should().BeEquivalentTo([CardSubtype.Kobold, CardSubtype.Shaman]);

        var dragon = game.Place(you, "Thunderbreak Regent", ZoneType.Hand);
        game.AddMana(you, "RR");
        (await game.CastAsync(you, dragon)).Should().BeFalse();
        game.AddMana(you, "1");
        (await game.CastAsync(you, dragon)).Should().BeTrue();
        await game.ResolveAsync();
        dragon.Zone.Should().Be(ZoneType.Battlefield);

        var bear = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(you, "G");
        (await game.CastAsync(you, bear)).Should().BeFalse();
        Dragons(game, you, 2);
        await Attack(game, you, game.Alice, source, fires: true, transforms: true);
    }

    [Fact]
    public async Task AnAdvisorFormChecksAdvisorsAndChangesTheAttacker()
    {
        const string line = "Whenever Herald attacks, if you control three or more Advisors, until end of turn, "
            + "Herald becomes an Advisor with base power and toughness 5/5 and gains flying.";
        var family = new TriggeredLineFamily();
        var row = new CardEntity { Name = "Herald", TypeLine = "Creature — Human", OracleText = line };
        var reading = Assert.IsType<LineReading>(family.Read(row, line));
        Assert.Equal(line, family.TryRender(reading));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value));
        using var game = new TestGame();
        var definition = CardDefinition.Creature("Herald", "", 3, 3).WithSubtype(CardSubtype.Human).WithAbility(frame);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        Dragons(game, game.Alice, 3);
        await Attack(game, game.Alice, game.Bob, source, fires: false, transforms: false);

        foreach (var _ in Enumerable.Range(0, 3))
            QualifiedAttackStunGame.Witness(game, game.Alice, CardSubtype.Advisor);
        await Attack(game, game.Alice, game.Bob, source, fires: true, transforms: true, formSubtype: CardSubtype.Advisor);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheThresholdMustHoldAtDeclarationAndAgainOnResolution(bool qualifiesAtDeclaration)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Nogi);
        Dragons(game, game.Alice, 2);
        var changer = QualifiedAttackStunGame.Witness(game, qualifiesAtDeclaration ? game.Alice : game.Bob, CardSubtype.Dragon);
        Dragons(game, game.Carol, 3);
        await Attack(game, game.Alice, game.Carol, source, fires: qualifiesAtDeclaration, transforms: false,
            respond: () => game.Services.Effects.Register(ControlEffects.Gain(changer,
                qualifiesAtDeclaration ? game.Bob : game.Alice)));
        game.Carol.LifeTotal.Should().Be(17);
    }

    [Fact]
    public async Task AReplacementThirdDragonCanMeetTheResolutionCheck()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Nogi);
        var dragons = Dragons(game, game.Alice, 3);
        var newThird = QualifiedAttackStunGame.Witness(game, game.Bob, CardSubtype.Dragon);
        await Attack(game, game.Alice, game.Bob, source, fires: true, transforms: true, respond: () =>
        {
            game.Services.Effects.Register(ControlEffects.Gain(dragons[^1], game.Bob));
            game.Services.Effects.Register(ControlEffects.Gain(newThird, game.Alice));
        });
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheThirdSeatUsesItsOwnEffectiveDragonsAndThereIsNoSecondAttack()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Carol, Nogi);
        Dragons(game, game.Carol, 2);
        var changeling = (Permanent)game.Place(game.Carol, "Universal Automaton");
        CurrentCharacteristics.HasSubtype(changeling, CardSubtype.Dragon).Should().BeTrue();
        var attackTypes = new List<bool>();
        game.Services.EventBus.Subscribe<CreatureAttacksEvent>(attack =>
        {
            if (attack.Attacker == source) attackTypes.Add(CurrentCharacteristics.HasSubtype(source, CardSubtype.Dragon));
        });

        await Attack(game, game.Carol, game.Alice, source, fires: true, transforms: true);
        attackTypes.Should().Equal(false);
        game.Alice.LifeTotal.Should().Be(15);
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task TheFiringChecksItsOwnControllerAndChangesTheSameSourceAfterTheft()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Bob, Nogi);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        Dragons(game, game.Alice, 3);
        var key = source.Ref;
        await Attack(game, game.Alice, game.Bob, source, fires: true, transforms: true,
            respond: () => game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol)));
        source.Ref.Should().Be(key);
        source.Controller.Should().BeSameAs(game.Carol);
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task AWaitingFiringDoesNotChangeNogiAfterItBlinks()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Nogi);
        Dragons(game, game.Alice, 3);
        var old = source.Ref;
        await Attack(game, game.Alice, game.Bob, source, fires: true, transforms: false, respond: () =>
        {
            game.Leave(source, ZoneType.Exile);
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        });
        source.Ref.Should().NotBe(old);
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task TheAbilityOnACopyUsesThatObjectThroughCleanup()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, Nogi);
        var copy = Assert.Single(TokenFactory.CreateCopies(original, game.Alice));
        await Verify(game, game.Alice, game.Bob, copy);
        CurrentCharacteristics.HasSubtype(original, CardSubtype.Dragon).Should().BeFalse();
        (original.GetEffectivePower(), original.GetEffectiveToughness()).Should().Be((3, 3));
    }

    [Fact]
    public async Task ACopyThatCoversNogiSuppressesItsDiscountUntilTheCopyEnds()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Nogi);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var copied = CopyEffects.RegisterCopy(game.Services.Effects, source, bear);
        var dragon = game.Place(game.Alice, "Thunderbreak Regent", ZoneType.Hand);
        game.AddMana(game.Alice, "1RR");
        source.GetEffectivePower().Should().Be(2);
        (await game.CastAsync(game.Alice, dragon)).Should().BeFalse();
        dragon.Zone.Should().Be(ZoneType.Hand);
        game.Services.Effects.Unregister(copied);
        (await game.CastAsync(game.Alice, dragon)).Should().BeTrue();
        await game.ResolveAsync();
        dragon.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ACopyThatCoversNogiSuppressesItsAttackTriggerUntilTheCopyEnds()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Nogi);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var copied = CopyEffects.RegisterCopy(game.Services.Effects, source, bear);
        Dragons(game, game.Alice, 3);
        await Attack(game, game.Alice, game.Bob, source, fires: false, transforms: false);
        game.Bob.LifeTotal.Should().Be(18);

        game.Services.Effects.Unregister(copied);
        await Attack(game, game.Alice, game.Bob, source, fires: true, transforms: true);
        game.Bob.LifeTotal.Should().Be(13);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task TheNewBaseKeepsCountersAndOtherTypesEvenWhenCombatDamageIsPrevented()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Nogi);
        game.Services.Effects.Register(TypeEffects.AddType(source, CardType.Artifact));
        game.Services.Effects.Register(TypeEffects.AddSubtype(source, CardSubtype.Equipment));
        CountersService.Add(source, CounterType.PlusOnePlusOne, 1);
        game.Services.Replacements.Register(TurnDamageShield.ToPlayerAndPermanents(game.Bob));
        Dragons(game, game.Alice, 3);

        await Attack(game, game.Alice, game.Bob, source, fires: true, transforms: true, formPt: (6, 6));
        game.Bob.LifeTotal.Should().Be(20);
        source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    [Fact]
    public async Task TheFormDoesNotAddCreatureToAnAttackerWhoseTypeChangedInResponse()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Nogi);
        game.Services.Effects.Register(TypeEffects.AddType(source, CardType.Artifact));
        Dragons(game, game.Alice, 3);
        game.Place(game.Alice, "Island", ZoneType.Library);
        source.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            game.Services.Effects.Register(TypeEffects.NotACreature(source));
            return PriorityAction.Pass;
        });
        var checkedForm = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            checkedForm = true;
            CurrentCharacteristics.Types(source).Should().BeEquivalentTo([CardType.Artifact]);
            source.GetEffectiveSubtypes().Should().BeEmpty();
            source.HasEffectiveKeyword("Flying").Should().BeTrue();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);
        checkedForm.Should().BeTrue();
        source.HasEffectiveKeyword("Flying").Should().BeFalse();
    }

    [Fact]
    public async Task AStackedFiringChangesTheCopiedSourceInTwoIndependentForks()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Nogi);
        Dragons(game, game.Alice, 3);
        SandboxGame? fork = null;
        SandboxGame? nested = null;
        await Attack(game, game.Alice, game.Bob, source, fires: true, transforms: true, respond: () =>
        {
            fork = Fork(game.Players, game.Services, 7713);
            nested = Fork(fork.State.Players, fork.Game.Services, 8871);
        });

        await Resolve(fork!);
        await Resolve(nested!);
        CurrentCharacteristics.HasSubtype(source, CardSubtype.Dragon).Should().BeFalse();

        static SandboxGame Fork(IReadOnlyList<Player> players, Majik.Core.Game.GameServices services, int seed) =>
            SandboxGame.From(players, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                services.Stack, services.TurnState, EmbeddedCardRepository.Shared);

        async Task Resolve(SandboxGame copy)
        {
            copy.State.IsComplete.Should().BeTrue();
            var bearer = (Permanent)copy.State.CardMap[source.InstanceId];
            CurrentCharacteristics.HasSubtype(bearer, CardSubtype.Dragon).Should().BeFalse();
            using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
            CurrentCharacteristics.HasSubtype(bearer, CardSubtype.Dragon).Should().BeTrue();
            (bearer.GetEffectivePower(), bearer.GetEffectiveToughness()).Should().Be((5, 5));
        }
    }

    private static Permanent[] Dragons(TestGame game, Player controller, int count) =>
        [.. Enumerable.Range(0, count).Select(_ => QualifiedAttackStunGame.Witness(game, controller, CardSubtype.Dragon))];

    private static async Task Attack(TestGame game, Player you, Player defender, Permanent source, bool fires, bool transforms,
        Action? respond = null, (int Power, int Toughness)? formPt = null, CardSubtype formSubtype = CardSubtype.Dragon)
    {
        var originalPt = (source.GetEffectivePower(), source.GetEffectiveToughness());
        var originalSubtypes = source.GetEffectiveSubtypes().ToArray();
        var originalTypes = CurrentCharacteristics.Types(source).ToArray();
        var originalColors = source.GetEffectiveColors().ToArray();
        var isLegendary = source.HasEffectiveSupertype(CardSupertype.Legendary);
        var fired = false;
        var afterCombat = false;
        game.Place(you, "Island", ZoneType.Library);
        source.ClearSummoningSickness();
        game.Script(you).QueueAttackers(new CombatPlan([new(source, defender)]));
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            fired = true;
            (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be(originalPt);
            game.Services.Stack.Count.Should().Be(fires ? 1 : 0);
            if (fires)
            {
                var occurrence = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
                occurrence.SourceObject.Should().Be(source.Ref);
                occurrence.Controller.Should().BeSameAs(you);
                occurrence.TargetRequests.Should().BeEmpty();
            }

            respond?.Invoke();
            return PriorityAction.Pass;
        });

        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            afterCombat = true;
            source.HasEffectiveKeyword("Flying").Should().Be(transforms);
            var expectedSubtypes = transforms
                ? originalSubtypes.Where(subtype => !CreatureTypes.IsCreatureType(subtype)).Append(formSubtype)
                : originalSubtypes;
            source.GetEffectiveSubtypes().Should().BeEquivalentTo(expectedSubtypes);
            (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be(transforms ? formPt ?? (5, 5) : originalPt);
            CurrentCharacteristics.Types(source).Should().BeEquivalentTo(originalTypes);
            source.GetEffectiveColors().Should().BeEquivalentTo(originalColors);
            source.HasEffectiveSupertype(CardSupertype.Legendary).Should().Be(isLegendary);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        fired.Should().BeTrue();
        afterCombat.Should().BeTrue();
        source.HasEffectiveKeyword("Flying").Should().BeFalse();
        source.GetEffectiveSubtypes().Should().BeEquivalentTo(originalSubtypes);
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be(originalPt);
    }
}
