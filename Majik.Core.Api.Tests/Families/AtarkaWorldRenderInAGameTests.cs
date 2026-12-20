using FluentAssertions;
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
using Majik.Core.Events;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class AtarkaWorldRenderInAGameTests
{
    internal const string Atarka = "Atarka, World Render";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = AttackingSubtypeDoubleStrikePartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EveryReadingGrantsDoubleStrikeToTheDeclaredDragon(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Fact]
    public async Task TheAuditRejectsChangedDoubleStrikeAttackReadings()
    {
        var original = Assert.Single(new TriggeredLineFamily().LinesOf(Atarka)).Reading;
        var runner = ProofRunner.For(new TriggeredLineProof());
        var mutants = runner.Mutations(original).Cast<LineReading>().ToArray();
        mutants.Should().HaveCount(10);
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
            yield return line.Replace("a Dragon", "a Bird", StringComparison.Ordinal);
            yield return line.Replace("you control", "an opponent controls", StringComparison.Ordinal);
            yield return line.Replace("it gains", "target creature gains", StringComparison.Ordinal);
            yield return line.Replace("double strike", "first strike", StringComparison.Ordinal);
            yield return line.Replace("end of turn", "end of combat", StringComparison.Ordinal);
        }
    }

    internal static Task Baseline(TestGame game, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature("Attack fixture", "", 2, 2).WithSubtypes(CardSubtype.Dragon);
        if (frame is not null) definition.WithAbility(frame);
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
        game.Place(game.Alice, "Forest", ZoneType.Library);
        return Verify(game, game.Alice, game.Bob, source);
    }

    internal static Task Verify(TestGame game, Player you, Player foe, Permanent source)
    {
        var dragon = Witness(game, you, CardSubtype.Dragon);
        var bear = Witness(game, you, CardSubtype.Bear);
        Witness(game, foe, CardSubtype.Dragon);
        return PlayAttack(game, you, source, [new(source, foe), new(dragon, foe), new(bear, foe)],
            [source, dragon], [source, dragon]);
    }

    [Fact]
    public async Task CounteringOneOfTwoFiringsLeavesOnlyTheOtherDragonWithDoubleStrike()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Atarka);
        var first = AttackingSubtypeTokenGame.Witness(game, game.Alice, CardSubtype.Dragon);
        var second = AttackingSubtypeTokenGame.Witness(game, game.Alice, CardSubtype.Dragon);
        var bear = AttackingSubtypeTokenGame.Witness(game, game.Alice, CardSubtype.Bear);
        var counter = game.Place(game.Bob, "Tale's End", ZoneType.Hand);
        foreach (var attacker in new[] { first, second, bear }) attacker.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Bob), new(bear, game.Bob)]));

        TriggeredAbility? countered = null;
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>().Where(firing => firing.Source == source).ToArray();
            firings.Should().HaveCount(2);
            countered = firings[0];
            game.AddMana(game.Bob, "1U");
            game.Script(game.Bob).QueueTargets([countered]);
            return new PriorityAction.CastSpell(counter, []);
        });

        var checkedGrants = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            checkedGrants = true;
            var granted = new[] { first, second }.Where(CombatAbilities.HasDoubleStrike).Should().ContainSingle().Which;
            var addressed = countered!.TriggeringObject!;
            addressed.Object.Should().NotBe(granted.Ref);
            new[] { first.Ref, second.Ref }.Should().Contain(addressed.Object);
            CombatAbilities.HasDoubleStrike(bear).Should().BeFalse();
            CombatAbilities.HasDoubleStrike(source).Should().BeFalse();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        checkedGrants.Should().BeTrue();
        counter.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.LifeTotal.Should().Be(12);
        new[] { first, second }.Should().OnlyContain(attacker => !CombatAbilities.HasDoubleStrike(attacker));
    }

    [Fact]
    public async Task CancellingAttackPaymentLeavesNoDoubleStrikeFiring()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Atarka);
        var dragon = Witness(game, game.Alice, CardSubtype.Dragon);
        game.Place(game.Bob, "Propaganda");
        game.Place(game.Alice, "Wastes");
        game.Place(game.Alice, "Wastes");
        var declared = game.Record<CreatureAttacksEvent>();
        var reversals = game.Record<DeclarationReversedEvent>();
        var triggered = game.Record<TriggeredAbilityTriggeredEvent>();
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(dragon, game.Bob)]));
        script.QueueAttackers(CombatPlan.None);
        script.QueueYesNo(true);
        var paymentQueries = 0;
        script.QueueMana(_ =>
        {
            paymentQueries++;
            return PaymentAnswer.Cancelled;
        });

        await game.RunTurnAsync(game.Alice);

        paymentQueries.Should().Be(1);
        reversals.Should().ContainSingle().Which.By.Should().BeSameAs(game.Alice);
        declared.Should().BeEmpty();
        triggered.Should().NotContain(e => e.Ability.Source == source);
        CombatAbilities.HasDoubleStrike(dragon).Should().BeFalse();
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADeckBuiltAtarkaCastsFromCommandAndGrantsDoubleStrikeToEachDeclaredDragon(int seats)
    {
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Atarka], repository, seats).Should().BeEmpty();
        DeckCheck.Problems([new(Atarka, 1, IsCommander: true), new("Universal Automaton", 1), new("Grizzly Bears", 1),
                new("Mountain", 49), new("Forest", 48)], [],
            GameFormat.Commander, repository, seats).Should().BeEmpty();

        var seat = new TestSeat(Deck: ScenarioKit.Library, Commanders: [Atarka]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        var source = (Permanent)you.Zones.Command.GetCards().Single();
        game.SetTurn(you);
        game.AddMana(you, "5RG");
        (await game.CastAsync(you, source)).Should().BeTrue();
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Battlefield);
        source.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeTrue();
        source.HasEffectiveKeyword("Flying").Should().BeTrue();
        source.HasEffectiveKeyword("Trample").Should().BeTrue();
        var changeling = (Permanent)game.Place(you, "Universal Automaton");
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        var anotherDefender = seats == 4 ? game.Bob : game.Alice;
        await PlayAttack(game, you, source, [new(source, game.Alice), new(changeling, anotherDefender), new(bear, game.Alice)],
            [source, changeling], [source, changeling]);
        game.Alice.LifeTotal.Should().Be(seats == 4 ? 26 : 24);
        if (seats == 4) game.Bob.LifeTotal.Should().Be(38);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheThirdSeatAttacksTwoDefendersAndOnlyItsDeclaredDragonsGainDoubleStrike()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Carol, Atarka);
        var changeling = (Permanent)game.Place(game.Carol, "Universal Automaton");
        var bear = Witness(game, game.Carol, CardSubtype.Bear);
        await PlayAttack(game, game.Carol, source, [new(source, game.Alice), new(changeling, game.Bob), new(bear, game.Bob)],
            [source, changeling], [source, changeling]);
        game.Alice.LifeTotal.Should().Be(8);
        game.Bob.LifeTotal.Should().Be(16);
    }

    [Fact]
    public async Task ATypeChangeInResponseDoesNotMoveTheGrantToANewDragon()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Atarka);
        var dragon = Witness(game, game.Alice, CardSubtype.Dragon);
        var bear = Witness(game, game.Alice, CardSubtype.Bear);
        await PlayAttack(game, game.Alice, source, [new(dragon, game.Bob), new(bear, game.Bob)], [dragon], [dragon], _ =>
        {
            game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(dragon));
            game.Services.Effects.Register(TypeEffects.AddSubtype(bear, CardSubtype.Dragon, untilEndOfTurn: true));
        });
        game.Bob.LifeTotal.Should().Be(14);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task AControllerChangeDuringPriorityDoesNotChangeTheRecipient()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Bob, Atarka);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        var dragon = Witness(game, game.Alice, CardSubtype.Dragon);
        var attackerRef = dragon.Ref;
        await PlayAttack(game, game.Alice, source, [new(dragon, game.Bob)], [dragon], [dragon], _ =>
        {
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
            game.Services.Effects.Register(ControlEffects.Gain(dragon, game.Carol));
        });
        source.Controller.Should().BeSameAs(game.Bob);
        dragon.Controller.Should().BeSameAs(game.Carol);
        dragon.Ref.Should().Be(attackerRef);
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ADepartedAttackerIsNotReplacedAndASurvivingFiringWorksWithoutAtarka(bool returns)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Atarka);
        var leaving = Witness(game, game.Alice, CardSubtype.Dragon);
        var survivor = Witness(game, game.Alice, CardSubtype.Dragon);
        var old = leaving.Ref;
        await PlayAttack(game, game.Alice, source, [new(leaving, game.Bob), new(survivor, game.Bob)],
            [leaving, survivor], [survivor], _ =>
            {
                game.Leave(source, ZoneType.Exile);
                game.Leave(leaving, ZoneType.Exile);
                if (returns) game.Services.Zones.MoveCard(leaving, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            });
        leaving.Ref.Should().NotBe(old);
        game.Bob.LifeTotal.Should().Be(16);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyOfAtarkaUsesItsOwnController()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var original = (Permanent)game.Place(game.Bob, Atarka);
        var copy = Assert.Single(TokenFactory.CreateCopies(original, game.Alice));
        await Verify(game, game.Alice, game.Bob, copy);
        CombatAbilities.HasDoubleStrike(original).Should().BeFalse();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task DamagePreventionLeavesEachAttackersKeywordGrantIntact()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Atarka);
        game.Services.Replacements.Register(new PreventAllDamageToYouAndYourPermanentsShield(game.Bob));
        await Verify(game, game.Alice, game.Bob, source);
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task OnlyAnOwnedParagraphGrantsDoubleStrikeEvenBesideAQuotedDuplicate(int ownPosition)
    {
        const string printed = "Whenever a Dragon you control attacks, it gains double strike until end of turn.";
        const string quote = $"Equipped creature has “Flying\n{printed}\nVigilance.”";
        var oracle = ownPosition switch
        {
            -1 => printed + "\n" + quote,
            1 => quote + "\n" + printed,
            _ => quote,
        };
        var row = new CardEntity { Name = "Atarka wording fixture", TypeLine = "Artifact — Equipment", OracleText = oracle };
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Permanent)DefinitionBuild.Build(CardDefinition.Artifact(row.Name, "{2}")
            .WithSubtypes(CardSubtype.Equipment).Build(), game.Alice);
        var bound = OracleTriggeredAbilityBinder.Bind(source, row, game.Alice, game.Players, game.Services.EventBus).ToArray();
        foreach (var ability in bound) source.AddAbility(ability);
        game.Place(game.Alice, source);

        var dragon = Witness(game, game.Alice, CardSubtype.Dragon);
        var expected = ownPosition == 0 ? Array.Empty<Permanent>() : new[] { dragon };
        bound.Should().HaveCount(expected.Length);
        await PlayAttack(game, game.Alice, source, [new(dragon, game.Bob)], expected, expected);
    }

    [Fact]
    public async Task WaitingAndStackedForksKeepTheirOwnAttackers()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Atarka);
        var dragon = Witness(game, game.Alice, CardSubtype.Dragon);
        var bear = Witness(game, game.Alice, CardSubtype.Bear);
        SandboxGame? waiting = null;
        SandboxGame? stacked = null;
        game.Services.EventBus.Subscribe<AttackersDeclaredEvent>(_ => waiting = Fork(game.Players, game.Services, 4577));

        await PlayAttack(game, game.Alice, source, [new(source, game.Bob), new(dragon, game.Bob), new(bear, game.Carol)],
            [source, dragon], [source, dragon], _ => stacked = Fork(game.Players, game.Services, 8853));

        var child = Fork(stacked!.State.Players, stacked.Game.Services, 9101);
        await Resolve(waiting!);
        await Resolve(stacked);
        await Resolve(child);

        static SandboxGame Fork(IReadOnlyList<Player> players, Majik.Core.Game.GameServices services, int seed) =>
            SandboxGame.From(players, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                services.Stack, services.TurnState, EmbeddedCardRepository.Shared);

        async Task Resolve(SandboxGame fork)
        {
            fork.Should().NotBeNull();
            fork.State.IsComplete.Should().BeTrue();
            var copiedSource = (Permanent)fork.State.CardMap[source.InstanceId];
            var copiedDragon = (Permanent)fork.State.CardMap[dragon.InstanceId];
            var copiedBear = (Permanent)fork.State.CardMap[bear.InstanceId];
            using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
            CombatAbilities.HasDoubleStrike(copiedSource).Should().BeTrue();
            CombatAbilities.HasDoubleStrike(copiedDragon).Should().BeTrue();
            CombatAbilities.HasDoubleStrike(copiedBear).Should().BeFalse();
        }
    }

    private static Permanent Witness(TestGame game, Player you, CardSubtype subtype) =>
        AttackingSubtypeTokenGame.Witness(game, you, subtype);

    private static async Task PlayAttack(TestGame game, Player you, Permanent source, AttackerDeclaration[] attacks,
        IReadOnlyList<Permanent> matching, IReadOnlyList<Permanent> granted, Action<TriggeredAbility[]>? respond = null)
    {
        var declared = game.Record<CreatureAttacksEvent>();
        var beforeBlockers = false;
        var checkedGrants = false;
        foreach (var attack in attacks) attack.Attacker.ClearSummoningSickness();
        game.Script(you).QueueAttackers(new CombatPlan(attacks));
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            beforeBlockers = true;
            var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>().Where(firing => firing.Source == source).ToArray();
            firings.Should().HaveCount(matching.Count);
            firings.Select(firing => firing.TriggeringObject!.Object).Should().BeEquivalentTo(matching.Select(card => card.Ref));
            firings.Should().OnlyContain(firing => firing.Controller == you && firing.SourceObject == source.Ref
                && firing.TargetRequests.Count == 0);
            attacks.Should().OnlyContain(attack => !CombatAbilities.HasDoubleStrike(attack.Attacker));
            respond?.Invoke(firings);
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            checkedGrants = true;
            var hits = attacks.Select(attack => attack.Attacker).Where(CombatAbilities.HasDoubleStrike);
            hits.Should().BeEquivalentTo(granted);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);

        beforeBlockers.Should().BeTrue();
        checkedGrants.Should().BeTrue();
        declared.Select(attack => attack.Attacker).Should().BeEquivalentTo(attacks.Select(attack => attack.Attacker));
        attacks.Should().OnlyContain(attack => !CombatAbilities.HasDoubleStrike(attack.Attacker));
    }
}
