using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily("max-speed")]
public sealed class SpeedGrantInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity row) => NamedCardFactory.DeclaredDefinitionOf(row.Name) is not null;

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Play(name, 2));

    public static TheoryData<string, int> CardsAtTwoAndFourSeats()
    {
        var cards = new TheoryData<string, int>();
        foreach (var name in FamilyRegistry.LineFamily("max-speed").PlayedCards())
        {
            cards.Add(name, 2);
            cards.Add(name, 4);
        }
        return cards;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(CardsAtTwoAndFourSeats))]
    public Task ThePrintedGrantComesAndGoesWithItsControllersSpeed(string name, int seats) => Play(name, seats);

    [Fact]
    public async Task TwoPrintedStartersStartSpeedAndOpponentsAdvanceItOnceOnYourTurn()
    {
        using var game = new TestGame(carol: new());
        var printed = EmbeddedCardRepository.Shared.GetByName("Hazoret, Godseeker")!;
        var generated = DefinitionGenerator.Generate(printed);
        generated.Refusals.Should().BeEmpty();
        game.Place(game.Alice, DefinitionBuild.Build(generated.Card!.Definition, game.Alice));
        game.Place(game.Alice, "Amonkhet Raceway");
        await game.ResolveAsync();

        game.Alice.Speed.Should().Be(1);
        game.Bob.Speed.Should().Be(0);
        game.Bob.LoseLife(1);
        game.Carol.LoseLife(1);
        game.Services.Triggers.PendingCount.Should().Be(1);
        await game.ResolveAsync();
        game.Alice.Speed.Should().Be(2);

        game.Bob.LoseLife(1);
        await game.ResolveAsync();
        game.Alice.Speed.Should().Be(2);
    }

    [Fact]
    public async Task SpeedCountsSharedLifeLossAndPaymentOnSeparateTurns()
    {
        using var game = Table.New(atLeast: 4);
        var source = game.Place(game.Alice, "Amonkhet Raceway");
        await game.ResolveAsync();
        game.Leave(source, ZoneType.Graveyard);

        game.SetTurn(game.Bob, turn: 2);
        Fx.PayLife(game.Carol, 1);
        await game.ResolveAsync();
        game.Alice.Speed.Should().Be(1);

        game.SetTurn(game.Alice, turn: 3);
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));
        Fx.DealDamageAny(game.Bob, 1, attacker);
        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Bob.LifeTotal.Should().Be(20);
        Fx.ChangeLifeTogether(game.Alice, game.Players.Skip(1).ToArray(), -1);
        game.Services.Triggers.PendingCount.Should().Be(1);
        await game.ResolveAsync();
        game.Alice.Speed.Should().Be(2);

        game.SetTurn(game.Alice, turn: 4);
        var before = game.Bob.LifeTotal;
        using (Fx.ChangeTogether(game.Bob))
        {
            Fx.PayLife(game.Bob, 1);
            Fx.GainLife(game.Bob, 1);
        }
        game.Bob.LifeTotal.Should().Be(before);
        await game.ResolveAsync();
        game.Alice.Speed.Should().Be(3);
    }

    [Fact]
    public void APrintedStaticGrantUsesTheSpeedOfTheControllerOfTheOriginalOrCopy()
    {
        using var game = Table.New(atLeast: 4);
        var original = (Permanent)game.Place(game.Alice, "Swiftwing Assailant");
        var copy = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        SpeedRules.Change(game.Alice, 3);
        SpeedRules.Change(game.Bob, 4);

        CopyEffects.RegisterCopy(game.Services.Effects, copy, original);
        original.GetEffectiveToughness().Should().Be(3);
        copy.GetEffectiveToughness().Should().Be(4);
        copy.HasEffectiveKeyword("Vigilance").Should().BeTrue();

        var theft = ControlEffects.Gain(original, game.Bob);
        game.Services.Effects.Register(theft);
        original.GetEffectiveToughness().Should().Be(4);
        game.Services.Effects.Unregister(theft);
        original.GetEffectiveToughness().Should().Be(3);
        original.HasEffectiveKeyword("Vigilance").Should().BeFalse();
    }

    [Fact]
    public void AGrantCanMaterializeAStaticAndAKeywordWithoutAPrintedFace()
    {
        using var game = Table.New();
        var source = game.Place(game.Alice, new Creature("Grant bearer", "", 2, 1));
        var bonus = NamedCardFactory.DeclaredDefinitionOf("Walking Sarcophagus")!.Faces[0].Abilities
            .OfType<MaxSpeedDef>().Single().Abilities.Single();
        var wrapper = new MaxSpeedDef(Seq.Of<AbilityDef>(bonus, new AbilityDef.Keyword("Lifelink")));
        wrapper.Materialize(new FrameBuildContext(source, new CardBuildContext(game.Alice, null, game.Services), 0));
        SpeedRules.Change(game.Alice, 3);
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((2, 1));
        source.HasEffectiveKeyword("Lifelink").Should().BeFalse();

        SpeedRules.Change(game.Alice, 1);
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((3, 3));
        source.HasEffectiveKeyword("Lifelink").Should().BeTrue();
    }

    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Library)]
    public void AGraveyardGrantIsUnregisteredWhenItsSourceLeaves(ZoneType destination)
    {
        using var game = Table.New();
        SpeedRules.Change(game.Alice, 4);
        var count = game.Services.Effects.EffectCount;
        var source = game.Place(game.Alice, "Goblin Surveyor", ZoneType.Graveyard);
        game.Services.Effects.EffectCount.Should().Be(count + 1);
        source.Abilities.OfType<ActivatedAbility>().Should().ContainSingle(a => a.ActivatedFrom == ZoneType.Graveyard);

        game.Services.Zones.MoveCard(source, ZoneType.Graveyard, destination, game.Alice);
        game.Services.Effects.EffectCount.Should().Be(count);
        source.Abilities.OfType<ActivatedAbility>().Should().NotContain(a => a.ActivatedFrom == ZoneType.Graveyard);
    }

    [Fact]
    public void ATokenThatCeasesToExistAlsoReleasesItsGraveyardGrant()
    {
        using var game = Table.New();
        var token = new Creature("Surveyor copy", "", 2, 2);
        token.MarkAsToken();
        token.SetOwner(game.Alice);
        SpeedRules.Change(game.Alice, 4);
        var count = game.Services.Effects.EffectCount;
        NamedCardFactory.DeclaredDefinitionOf("Goblin Surveyor")!.Faces[0].Abilities.OfType<MaxSpeedDef>().Single()
            .Materialize(new FrameBuildContext(token, new CardBuildContext(game.Alice, null, game.Services), 0));
        game.Place(game.Alice, token, ZoneType.Graveyard);
        game.Services.Effects.EffectCount.Should().Be(count + 1);

        game.CheckStateBasedActions();

        game.Alice.Zones.Graveyard.CardsView.Should().NotContain(token);
        game.Services.Effects.EffectCount.Should().Be(count);
    }

    [Fact]
    public async Task ADepartingPlayersPendingSpeedTriggerLeavesWithThem()
    {
        using var game = Table.New(atLeast: 4);
        game.Place(game.Alice, "Starting Column");
        await game.ResolveAsync();
        game.Bob.LoseLife(1);
        game.Services.Triggers.PendingCount.Should().Be(1);

        using (game.Game.EnterScope()) game.Game.Leave(game.Alice, LeaveReason.Conceded);

        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Alice.IsInGame.Should().BeFalse();
        game.Players.Skip(1).Select(player => player.Speed).Should().OnlyContain(speed => speed == 0);
    }

    private static async Task Play(string name, int seats)
    {
        var face = NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[0];
        var printed = face.Abilities.OfType<MaxSpeedDef>().Should().ContainSingle().Which;
        var child = printed.Abilities.Should().ContainSingle().Which;
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var graveyard = child is ActivatedAbilityDef { ActivatedFrom: ZoneType.Graveyard };
        var source = (Permanent)game.Place(you, name, graveyard ? ZoneType.Graveyard : ZoneType.Battlefield);
        source.ClearSummoningSickness();
        if (source.IsTapped) source.Untap();
        SpeedRules.Change(you, 3);
        SpeedRules.Change(game.Bob, 4);
        var grant = source.AbilitiesOfEveryFace.OfType<ConditionalSelfGrant>()
            .Should().ContainSingle(candidate => SpeedRules.IsMaxSpeedGrant(candidate)).Which;
        source.Abilities.Should().NotContain(grant.Ability);
        if (graveyard)
        {
            var draw = you.Zones.Library.CardsView[0];
            game.AddMana(you, "{3}");
            var activation = Assert.IsType<ActivatedAbility>(grant.Ability);
            (await game.ActivateAsync(you, activation)).Should().BeFalse();
            SpeedRules.Change(you, 1);
            source.Abilities.OfType<ActivatedAbility>().Should()
                .ContainSingle(candidate => candidate.ActivatedFrom == ZoneType.Graveyard).Which.Should().BeSameAs(activation);
            (await game.ActivateAsync(you, activation)).Should().BeTrue();
            source.Zone.Should().Be(ZoneType.Exile);
            you.ManaPool.Total.Should().Be(0);
            SpeedRules.Change(you, -1);
            await game.ResolveAsync();
            draw.Zone.Should().Be(ZoneType.Hand);
            return;
        }

        var power = source.GetEffectivePower();
        var toughness = source.GetEffectiveToughness();
        SpeedRules.Change(you, 1);
        source.Abilities.Should().ContainSingle(ability => ReferenceEquals(ability, grant.Ability));
        switch (child)
        {
            case TapManaDef mana:
                var pool = ManaCounts.Of(ManaCost.Parse(mana.Outputs.Single()));
                (await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, Assert.IsType<ManaAbility>(grant.Ability))))
                    .Should().BeTrue();
                you.ManaPool.Counts.Should().Be(pool);
                game.Services.Stack.GetAll().Should().BeEmpty();
                source.IsTapped.Should().BeTrue();
                break;
            case AbilityDef.Static continuous:
                foreach (var part in continuous.Effect.Parts)
                {
                    if (part is LayerPart.PtModify { Delta: { Power: Quantity.Constant p, Toughness: Quantity.Constant t } })
                        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((power + p.Value, toughness + t.Value));
                    if (part is LayerPart.Abilities { Change: AbilityChange.AddAbilities added })
                        foreach (var keyword in added.Added.OfType<AbilityDef.Keyword>())
                            source.HasEffectiveKeyword(keyword.Name).Should().BeTrue();
                }
                SpeedRules.Change(you, -1);
                (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((power, toughness));
                source.Abilities.Should().NotContain(grant.Ability);
                break;
            case ActivatedAbilityDef activation:
                await PlayActivation(game, source, Assert.IsType<ActivatedAbility>(grant.Ability), activation);
                break;
            case TriggeredAbilityDef trigger:
                await PlayTrigger(game, source, trigger);
                break;
            case CostModifierDef:
                var bear = game.Place(you, "Grizzly Bears", ZoneType.Hand);
                game.AddMana(you, "{G}");
                SpeedRules.Change(you, -1);
                (await game.CastAsync(you, bear)).Should().BeFalse();
                SpeedRules.Change(you, 1);
                (await game.CastAsync(you, bear)).Should().BeTrue();
                await game.ResolveAsync();
                bear.Zone.Should().Be(ZoneType.Battlefield);
                break;
            default:
                throw new InvalidOperationException($"A game for {child} is missing.");
        }
    }

    private static async Task PlayActivation(TestGame game, Permanent source, ActivatedAbility ability, ActivatedAbilityDef frame)
    {
        var you = game.Alice;
        var creature = (Permanent)game.Place(you, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var oldHand = game.Place(you, "Forest", ZoneType.Hand);
        var draw = you.Zones.Library.CardsView[0];
        if (frame.Costs.OfType<CostDef.Mana>().FirstOrDefault() is { } mana) game.AddMana(you, mana.Cost);
        if (frame.Costs.Any(cost => cost is CostDef.Sacrifice)) game.Script(you).QueueFromBattlefield(creature);
        if (frame.Costs.Any(cost => cost is CostDef.Discard) || frame.Effect is EffectDef.Instructions)
            game.Script(you).QueueFromHand(oldHand);
        (await game.ActivateAsync(you, ability, frame.Targets.Count == 0 ? [] : [creature])).Should().BeTrue();
        SpeedRules.Change(you, -1);
        await game.ResolveAsync();

        if (frame.Costs.Any(cost => cost is CostDef.SacrificeSelf)) source.Zone.Should().Be(ZoneType.Graveyard);
        if (frame.Costs.Any(cost => cost is CostDef.Sacrifice)) creature.Zone.Should().Be(ZoneType.Graveyard);
        if (frame.Costs.Any(cost => cost is CostDef.Discard)) oldHand.Zone.Should().Be(ZoneType.Graveyard);
        switch (frame.Effect)
        {
            case EffectDef.Draw:
                draw.Zone.Should().Be(ZoneType.Hand);
                break;
            case EffectDef.Instructions:
                draw.Zone.Should().Be(ZoneType.Hand);
                oldHand.Zone.Should().Be(ZoneType.Graveyard);
                you.Zones.Hand.Count.Should().Be(2);
                break;
            case EffectDef.GrantKeywords:
                creature.HasEffectiveKeyword("Haste").Should().BeTrue();
                other.HasEffectiveKeyword("Haste").Should().BeFalse();
                break;
            case EffectDef.PutCounters:
                creature.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
                other.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
                break;
            default:
                throw new InvalidOperationException($"A game for {frame.Effect} is missing.");
        }
    }

    private static async Task PlayTrigger(TestGame game, Permanent source, TriggeredAbilityDef frame)
    {
        var you = game.Alice;
        var opponents = game.Players.Skip(1).ToArray();
        var libraries = opponents.Select(p => p.Zones.Library.Count).ToArray();
        var creature = (Permanent)game.Place(you, "Grizzly Bears");
        if (frame.Targets.Count > 0) game.Script(you).QueueTargets([creature]);
        switch (frame.When)
        {
            case TriggerDef.PlayerDraws:
                Fx.DrawCardsForTests(you, 1);
                await game.ResolveAsync();
                opponents.Select(p => p.Zones.Library.Count).Should().Equal(libraries.Select(count => count - 2));
                break;
            case TriggerDef.ObjectLeaves:
                game.Leave(creature, ZoneType.Graveyard);
                SpeedRules.Change(you, -1);
                await game.ResolveAsync();
                you.LifeTotal.Should().Be(21);
                opponents.Should().OnlyContain(p => p.LifeTotal == 19);
                break;
            case TriggerDef.YourStep { Step: StepStateType.BeginningOfCombat }:
                await game.BeginStepAsync(StepStateType.BeginningOfCombat);
                creature.HasEffectiveKeyword("Double strike").Should().BeTrue();
                source.HasEffectiveKeyword("Double strike").Should().BeFalse();
                break;
            case TriggerDef.YourStep { Step: StepStateType.End }:
                await game.BeginStepAsync(StepStateType.End);
                var zombie = you.Zones.Battlefield.CardsView.OfType<Permanent>()
                    .Should().ContainSingle(card => card.IsToken).Which;
                (zombie.GetEffectivePower(), zombie.GetEffectiveToughness()).Should().Be((2, 2));
                zombie.GetEffectiveColors().Should().Equal(ManaColor.Black);
                zombie.GetEffectiveSubtypes().Should().Contain(Majik.Core.Cards.Types.CardSubtype.Zombie);
                break;
            case TriggerDef.YourStep { Step: StepStateType.Upkeep }:
                var top = you.Zones.Library.CardsView[0];
                await game.BeginStepAsync(StepStateType.Upkeep);
                top.Zone.Should().Be(ZoneType.Exile);
                game.SetTurn(you);
                (await game.ActAsync(you, new PriorityAction.PlayLand(top))).Should().BeTrue();
                break;
            default:
                throw new InvalidOperationException($"A game for {frame.When} is missing.");
        }
    }
}
