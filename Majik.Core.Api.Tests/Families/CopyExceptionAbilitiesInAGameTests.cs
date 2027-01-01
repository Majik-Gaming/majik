using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CopyExceptionAbilitiesInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheCopiedTargetingTriggerSacrificesItsOwnBearer(int seats, bool token)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        var giant = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(_ => giant);
        var image = await ScenarioKit.Cast(game, game.Alice, "Phantasmal Image", "1U");
        await game.ResolveAsync();
        image.Zone.Should().Be(ZoneType.Battlefield);

        ICard bearer = image;
        if (token)
        {
            using (game.Game.EnterScope())
                bearer = TokenFactory.CreateCopies((Permanent)image, game.Alice).Should().ContainSingle().Subject;
            ScenarioKit.Leave(game, image);
            if (seats == 3)
            {
                game.Services.Effects.Register(ControlEffects.Gain((Permanent)bearer, game.Carol));
                bearer.Controller.Should().BeSameAs(game.Carol);
            }
        }

        await ScenarioKit.Cast(game, game.Alice, "Giant Growth", "G", bearer);
        await game.ResolveAsync();

        ((Permanent)bearer).IsPresentOnBattlefield.Should().BeFalse("its copied trigger sacrifices the targeted bearer before Giant Growth");
        ((Permanent)giant).IsPresentOnBattlefield.Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheQuotedActivationReturnsTheNewBearerToHand(int seats)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        var giant = game.Place(game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(giant);
        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Mercurial Pretender", "4U");
        await game.ResolveAsync();

        var ability = CopyEffects.RebindablePrintedAbilities(copy).OfType<IActivatedAbility>().Should().ContainSingle().Subject;
        game.AddMana(game.Alice, "2UU");
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateAbility(ability, []))).Should().BeTrue();
        await game.ResolveAsync();

        copy.Zone.Should().Be(ZoneType.Hand);
        giant.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheShieldCounterDependsOnWhoControlsTheDonor(int seats, bool own)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        var giant = game.Place(own ? game.Alice : game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(giant);
        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Undercover Operative", "2UU");
        await game.ResolveAsync();

        copy.GetEffectiveName().Should().Be("Hill Giant");
        copy.Counters.Count(CounterType.Shield).Should().Be(own ? 1 : 0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASecondAcceptedCopySupersedesTheFirstEntryCounters(int seats)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        game.Place(game.Alice, "Glorious Anthem");
        var giant = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(_ => null);
        var clone = await game.EnterAsync(game.Alice, "Clone");
        game.Script(game.Alice).QueueFromPile(clone);
        game.Script(game.Alice).QueueFromPile(giant);
        var ego = (Permanent)game.Place(game.Alice, "Altered Ego", ZoneType.Hand);
        await ScenarioKit.CastForX(game, game.Alice, ego, 2, "4GU");
        await game.ResolveAsync();

        ego.GetEffectiveName().Should().Be("Hill Giant");
        ego.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADirectEntryOffersOnlyDonorsWithManaValueZero(int seats)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        Permanent token;
        using (game.Game.EnterScope())
            token = TokenFactory.CreateOnBattlefield(new(2, 2, Subtypes: [CardSubtype.Bear]), game.Bob);
        game.Script(game.Alice).QueueFromPile(choices => choices.Should().ContainSingle().Which);

        var copy = (Permanent)await game.EnterAsync(game.Alice, "Mockingbird");

        copy.GetEffectiveName().Should().Be("Bear Token");
        copy.HasEffectiveKeyword("Flying").Should().BeTrue();
        CurrentCharacteristics.HasSubtype(copy, CardSubtype.Bird).Should().BeTrue();
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MockingbirdCountsTheManaAddedByACostIncrease(int seats)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        game.Place(game.Bob, "Sphere of Resistance");
        var courser = game.Place(game.Bob, "Centaur Courser");
        game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(choices => choices.Should().ContainSingle().Which);
        var bird = (Permanent)game.Place(game.Alice, "Mockingbird", ZoneType.Hand);
        var spell = await ScenarioKit.CastForX(game, game.Alice, bird, 1, "2U");
        spell.TotalManaSpentThisCast.Should().Be(3);
        await game.ResolveAsync();

        bird.GetEffectiveName().Should().Be(courser.Name);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CopycrookConnivesOnItsOwnAttack(int seats)
    {
        using var game = NodePilot.Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var giant = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(giant);
        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Copycrook", "2UU");
        await game.ResolveAsync();
        copy.HasSummoningSickness = false;
        var actions = game.Record<KeywordActionEvent>();
        var discard = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(discard);

        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(copy, game.Bob)]));
        await game.RunTurnAsync(game.Alice);

        actions.Should().ContainSingle().Which.Objects.Should().ContainSingle().Which.Should().BeSameAs(copy);
        copy.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        giant.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DethroneIsAnAbilityOfTheNewBearer(int seats)
    {
        using var game = NodePilot.Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var giant = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(giant);
        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Dack's Duplicate", "2UR");
        await game.ResolveAsync();
        copy.HasEffectiveKeyword("Haste").Should().BeTrue();

        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(copy, game.Bob)]));
        await game.RunTurnAsync(game.Alice);

        copy.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        ((Permanent)giant).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAutonCopyAttacksWithMyriad(int seats)
    {
        using var game = NodePilot.Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var giant = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(giant);
        for (var i = 2; i < seats; i++) game.Script(game.Alice).QueueYesNo(true);
        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Auton Soldier", "4UU");
        await game.ResolveAsync();
        copy.HasSummoningSickness = false;
        CurrentCharacteristics.HasType(copy, CardType.Artifact).Should().BeTrue();

        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(copy, game.Bob)]));
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            var combat = game.Game.Combat!;
            var tokens = combat.AttackingCreatures().Where(creature => creature.IsToken).ToArray();
            Assert.Equal(seats - 2, tokens.Length);
            Assert.All(tokens, token =>
            {
                Assert.True(token.IsTapped && combat.AttackOf(token) is { Declared: false });
                Assert.Equal("Hill Giant", token.GetEffectiveName());
            });
            return PriorityAction.Pass;
        });
        var moves = game.Record<CardMovedEvent>();
        await game.RunTurnAsync(game.Alice);

        moves.Count(move => move.ToZone == ZoneType.Exile && move.Card is Permanent { IsToken: true })
            .Should().Be(seats - 2);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task SparkDoubleCountsTheEntrantsTypesIncludingItsOwnStaticAbility(int seats, bool ownStatic)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        LayerPart[] animation = [new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])),
            new LayerPart.PtSet(PtFormula.Of(4, 4))];
        var printed = new PrintedFace("Animated walker", "{2}{W}{W}", ownStatic ? Seq.Of(CardType.Planeswalker, CardType.Creature) : Seq.Of(CardType.Planeswalker),
            Supertypes: Seq.Of(CardSupertype.Legendary), Loyalty: 4, Power: ownStatic ? 4 : null, Toughness: ownStatic ? 4 : null);
        var effect = new ContinuousEffectDef(Selector.Source, [.. animation],
            DurationDef.UntilEndOfTurn);
        var losesCreature = new AbilityDef.Static(new ContinuousEffectDef(Selector.Source,
            [new LayerPart.Type(TypeChange.Remove(types: [CardType.Creature]))], DurationDef.WhileAbilityExists));
        var face = new FaceDef(printed, ownStatic ? Seq.Of<AbilityDef>(losesCreature) : default);
        var definition = new CardDefinition(printed.Name, Layout.Normal, Seq.Of(face), "test:entry-copy-of-walker");
        var walker = (Permanent)DefinitionBuild.Build(definition, game.Alice);
        if (ownStatic) walker.SetTransientLoyalty(4);
        game.Place(game.Alice, walker);
        if (!ownStatic)
            foreach (var layer in (Layer[])[Layer.Type, Layer.PT_SetBase])
                game.Services.Effects.Register(new DefinedEffect(effect, layer, walker));
        walker.IsEffectivelyCreature().Should().Be(!ownStatic);
        game.Script(game.Alice).QueueFromPile(walker);

        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Spark Double", "3U");
        await game.ResolveAsync();

        copy.IsEffectivelyCreature().Should().BeFalse();
        copy.Counters.Count(CounterType.Loyalty).Should().Be(5);
        copy.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        copy.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeFalse();
    }
}
