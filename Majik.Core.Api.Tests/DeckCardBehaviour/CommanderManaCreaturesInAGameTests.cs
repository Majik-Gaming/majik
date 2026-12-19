using FluentAssertions;
using Majik.Bot.Heuristic;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class CommanderManaCreaturesInAGameTests
{
    private const string Cobra = "Lotus Cobra";
    private const string Druid = "Paradise Druid";
    private const string Loamspeaker = "Llanowar Loamspeaker";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Cobra, 1)]
    public async Task Cobra_AsksForTheColorOnResolution_AndTheChosenManaPaysForASpell(int seats)
    {
        var table = Table(seats, new Seat(Hand: ["Forest", "Lightning Bolt"], Battlefield: [Cobra]),
            new Seat(Battlefield: ["Grizzly Bears"]));
        using var facade = table.Facade;
        var land = table.In(table.Alice, ZoneType.Hand, "Forest");
        var cobra = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Cobra);
        var bolt = table.In(table.Alice, ZoneType.Hand, "Lightning Bolt");
        var bears = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(bears.InstanceId);
        var manaWhenStacked = new List<int>();
        facade.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is ITriggeredAbility trigger && ReferenceEquals(trigger.Source, cobra))
                manaWhenStacked.Add(table.Alice.ManaPool.Total);
        });
        var colorPrompts = 0;
        table.ChoiceAnswer = prompt =>
        {
            if (prompt.ChoiceOptions is not { } options || !options.Any(o => o.Label == "Red"))
                return null;
            prompt.PlayerId.Should().Be(table.Alice.Id);
            options.Select(o => o.Label).Should().BeEquivalentTo(new[] { "White", "Blue", "Black", "Red", "Green" });
            table.Alice.ManaPool.Total.Should().Be(0);
            colorPrompts++;
            return new ChoiceCommand(prompt.ChoiceView!.Kind, [options.Single(o => o.Label == "Red").Id]);
        };

        await table.RunAsync(table.InMain(
            () => new PlayLandCommand(land.InstanceId),
            () =>
            {
                var mana = table.Alice.ManaPool.Units.Should().ContainSingle().Subject;
                mana.Color.Should().Be(ManaColor.Red);
                mana.Source.Should().Be(cobra.Ref);
                mana.Lasts.Should().Be(ManaDuration.Step);
                return LiveTable.Cast(bolt);
            }));

        table.Problems.Should().BeEmpty();
        manaWhenStacked.Should().Equal(0);
        colorPrompts.Should().Be(1);
        bolt.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Graveyard);
        table.Alice.ManaPool.Total.Should().Be(0);
    }

    [Fact]
    public async Task Cobra_StillResolvesAfterAResponseBlinksItsSource()
    {
        using var game = new TestGame();
        var cobra = (Permanent)game.Place(game.Alice, Cobra);
        var sourceAtTrigger = cobra.Ref;
        var blink = game.Place(game.Alice, "Cloudshift", ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        game.Script(game.Alice).QueueTargets([cobra]);
        game.Script(game.Alice).QueueChoice(picks => [picks.OfType<ManaColor>().Single(c => c == ManaColor.Red)]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Stack.Top.Should().BeAssignableTo<ITriggeredAbility>();
            return new PriorityAction.CastSpell(blink, []);
        });

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();

        blink.Zone.Should().Be(ZoneType.Graveyard);
        cobra.Zone.Should().Be(ZoneType.Battlefield);
        cobra.Ref.Should().NotBe(sourceAtTrigger, "CR 400.7");
        var mana = game.Alice.ManaPool.Units.Should().ContainSingle().Subject;
        mana.Color.Should().Be(ManaColor.Red);
        mana.Source.Should().Be(sourceAtTrigger, "CR 113.7a: the trigger survives its original source");
    }

    [Fact]
    public async Task Cobra_FollowsItsCurrentControllerUntilTheTriggerIsOnTheStack()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var cobra = (Permanent)game.Place(game.Alice, Cobra);
        var fourth = game.Players.Last();
        game.Services.Effects.Register(ControlEffects.Gain(cobra, fourth));
        cobra.Controller.Should().BeSameAs(fourth);

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        game.Players.Should().OnlyContain(player => player.ManaPool.Total == 0);

        game.Script(fourth).QueueChoice(picks => [picks.OfType<ManaColor>().Single(c => c == ManaColor.Blue)]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Stack.Top.Should().BeAssignableTo<ITriggeredAbility>()
                .Which.Controller.Should().BeSameAs(fourth);
            fourth.ManaPool.Total.Should().Be(0);
            game.Services.Effects.Register(ControlEffects.Gain(cobra, game.Bob));
            return PriorityAction.Pass;
        });

        game.Enter(fourth, "Forest");
        await game.ResolveAsync();

        cobra.Controller.Should().BeSameAs(game.Bob);
        fourth.ManaPool.Blue.Should().Be(1);
        fourth.ManaPool.Total.Should().Be(1);
        game.Bob.ManaPool.Total.Should().Be(0);
    }

    [Fact]
    public async Task Cobra_AutomatedSeatCanResolveTheColorChoice()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Cobra);
        game.SetAgent(game.Alice, new HeuristicBotAgent());

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();

        game.Alice.ManaPool.Total.Should().Be(1);
        game.Alice.ManaPool.Colorless.Should().Be(0);
        game.Bob.ManaPool.Total.Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Druid, 1)]
    public async Task Druid_TargetingTracksUntappedTappedAndNaturallyUntappedAgain(int seats)
    {
        using var game = new TestGame(alice: new(Deck: ["Wastes", "Wastes"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var druid = (Permanent)game.Place(game.Alice, Druid);
        var bears = game.Place(game.Alice, "Grizzly Bears");
        var opponent = game.Players.Last();

        await GrowthTargets(game.Alice, druid, true);
        await GrowthTargets(opponent, bears, false);

        var green = druid.Abilities.OfType<IManaAbility>().Single(a => a.ManaGenerated.Green == 1);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(druid, green))).Should().BeTrue();
        druid.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.Green.Should().Be(1);
        await GrowthTargets(opponent, druid, true);

        await game.RunTurnAsync(game.Alice, turn: 2);
        druid.IsTapped.Should().BeFalse();
        await GrowthTargets(opponent, bears, false);

        var blink = game.Place(game.Alice, "Cloudshift", ZoneType.Hand);
        var oldDruid = druid.Ref;
        game.AddMana(game.Alice, "W");
        (await game.CastAsync(game.Alice, blink, druid)).Should().BeTrue();
        await game.ResolveAsync();
        druid.Ref.Should().NotBe(oldDruid);
        await GrowthTargets(opponent, bears, false);

        async Task GrowthTargets(Player caster, ICard target, bool includesDruid)
        {
            var growth = game.Place(caster, "Giant Growth", ZoneType.Hand);
            game.AddMana(caster, "G");
            (await game.CastAsync(caster, growth, target)).Should().BeTrue();
            var candidates = game.Script(caster).TargetRequestsSeen.Last().LegalCandidates;
            candidates.Should().Contain(bears);
            candidates.Contains(druid).Should().Be(includesDruid, "CR 702.11b");
            await game.ResolveAsync();
            growth.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Loamspeaker, 2)]
    public async Task Loamspeaker_AnimatesTheChosenNewLand_WhichAttacksWithHasteThenReturnsToALand(int seats)
    {
        var table = Table(seats, new Seat(Hand: ["Island"], Battlefield: [Loamspeaker, "Forest"]),
            new Seat(Battlefield: ["Mountain"]));
        using var facade = table.Facade;
        var speaker = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Loamspeaker);
        var animation = speaker.Abilities.OfType<ActivatedAbility>().Single();
        var island = (Permanent)table.In(table.Alice, ZoneType.Hand, "Island");
        var forest = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Forest");
        table.PreferTargets.Add(island.InstanceId);
        table.Attack.Add(island.InstanceId);
        var observedAnimation = false;

        await table.RunAsync(table.InMain(
            () => new PlayLandCommand(island.InstanceId),
            () => new ActivateAbilityCommand(speaker.InstanceId, animation.Id),
            () =>
            {
                speaker.IsTapped.Should().BeTrue();
                var animated = facade.ContinuousEffects.Compute(island).Should().BeOfType<CreatureCharacteristics>().Subject;
                (animated.Power, animated.Toughness).Should().Be((3, 3));
                animated.Types.Should().BeEquivalentTo(new[] { CardType.Land, CardType.Creature });
                animated.Subtypes.Should().Contain([CardSubtype.Island, CardSubtype.Elemental]);
                animated.Keywords.Should().Contain("Haste");
                island.Abilities.OfType<IManaAbility>().Should().Contain(a => a.ManaGenerated.Blue == 1);
                forest.IsEffectivelyCreature().Should().BeFalse();
                observedAnimation = true;
                return null;
            }));

        table.Problems.Should().BeEmpty();
        table.Bob.LifeTotal.Should().Be(17);
        observedAnimation.Should().BeTrue();
        island.IsEffectivelyCreature().Should().BeFalse("CR 514.2");
        island.GetEffectiveSubtypes().Should().NotContain(CardSubtype.Elemental);
        island.HasEffectiveKeyword("Haste").Should().BeFalse();
        island.Abilities.OfType<IManaAbility>().Should().Contain(a => a.ManaGenerated.Blue == 1);
    }

    [Fact]
    public async Task Loamspeaker_RejectsWrongTiming_AndDoesNotReplaceALostTarget()
    {
        using var game = new TestGame();
        var speaker = (Permanent)game.Place(game.Alice, Loamspeaker);
        var left = (Permanent)game.Place(game.Alice, "Forest");
        var chosen = (Permanent)game.Place(game.Alice, "Island");
        var opponents = game.Place(game.Bob, "Mountain");
        var animation = speaker.Abilities.OfType<ActivatedAbility>().Single();

        game.SetTurn(game.Alice, StepStateType.Upkeep);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateAbility(animation, []))).Should().BeFalse();
        speaker.IsTapped.Should().BeFalse();

        game.SetTurn(game.Alice);
        var growth = game.Place(game.Bob, "Giant Growth", ZoneType.Hand);
        game.AddMana(game.Bob, "G");
        (await game.CastAsync(game.Bob, growth, speaker)).Should().BeTrue();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateAbility(animation, []))).Should().BeFalse();
        speaker.IsTapped.Should().BeFalse("CR 307.5: activating as a sorcery requires an empty stack");
        await game.ResolveAsync();

        var response = game.Place(game.Bob, "Boomerang", ZoneType.Hand);
        game.AddMana(game.Bob, "UU");
        (await game.ActivateAsync(game.Alice, animation, chosen)).Should().BeTrue();
        game.Script(game.Alice).TargetRequestsSeen.Single().LegalCandidates.Should().BeEquivalentTo(new[] { left, chosen })
            .And.NotContain(opponents);
        speaker.IsTapped.Should().BeTrue();

        (await game.CastAsync(game.Bob, response, chosen)).Should().BeTrue();
        await game.ResolveAsync();
        chosen.Zone.Should().Be(ZoneType.Hand);
        speaker.IsTapped.Should().BeTrue();
        left.IsEffectivelyCreature().Should().BeFalse("a target that leaves is not replaced (CR 608.2b)");
    }

    private static LiveTable Table(int seats, Seat alice, Seat bob) =>
        seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
}
