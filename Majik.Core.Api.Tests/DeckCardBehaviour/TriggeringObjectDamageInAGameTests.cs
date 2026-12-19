using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>CR 113.7a, 120.7 and 608.2h. A typed trigger instructs the entering permanent
/// to deal fixed damage. The resolving ability still supplies the targeting context.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed partial class TriggeringObjectDamageInAGameTests
{
    private const int Damage = 2;

    private static readonly TriggerDef.ObjectEnters AnotherDragon = new(TriggerPlayer.You,
        ObjectFilter.Is(CardSubtype.Dragon), Another: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBearerTargetsAndPaysWard_TheStolenEntrantDealsDamageWithItsCurrentColor(bool pay)
    {
        using var game = new TestGame(carol: new());
        var bearer = game.Place(game.Alice, TargetingBearer(game.Alice, AnotherDragon));
        var target = (Permanent)game.Place(game.Carol, "Tolarian Terror");
        target.AddAbility(new ProtectionAbility("blue"));
        var dealer = game.Enter(game.Alice, Dragon(game.Alice));
        game.Services.Effects.Register(ControlEffects.Gain(dealer, game.Carol));
        game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Lifelink"));
        game.Script(game.Alice).QueueTargets([target]);
        game.AddMana(game.Carol, "{2}");
        if (pay)
        {
            game.AddMana(game.Alice, "{2}");
            game.Script(game.Alice).QueueYesNo(true);
        }
        var damage = game.Record<DamageDealtEvent>();
        var stacked = new List<(object Source, Player? Controller, object? Target)>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility ability)
                stacked.Add((ability.Source, ability.ControllerWhenTriggered, ability.ChosenTargets.FirstOrDefault()?.FirstOrDefault()));
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Effects.Register(ColorEffects.BecomesColors(dealer, [ManaColor.Red]));
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();

        var firing = stacked.Should().ContainSingle(a => ReferenceEquals(a.Source, bearer)).Subject;
        firing.Controller.Should().BeSameAs(game.Alice);
        firing.Target.Should().BeSameAs(target, "the green bearer can target through protection from the blue entrant");
        stacked.Should().ContainSingle(a => ReferenceEquals(a.Source, target), "Carol's ward sees Alice's ability");
        game.Carol.ManaPool.Total.Should().Be(2, "ward asks the ability's controller to pay");
        if (pay)
        {
            var hit = damage.Should().ContainSingle().Subject;
            hit.SourceCard.Should().BeSameAs(dealer);
            hit.ExplicitSource!.Object.Should().Be(dealer.Ref);
            hit.TargetCard.Should().BeSameAs(target);
            hit.Amount.Should().Be(Damage);
            game.Carol.LifeTotal.Should().Be(20 + Damage, "the red dealer has lifelink under Carol's control");
            game.Alice.ManaPool.Total.Should().Be(0);
        }
        else
        {
            damage.Should().BeEmpty();
            game.Carol.LifeTotal.Should().Be(20);
        }
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, "red")]
    [InlineData(true, "red")]
    [InlineData(false, "Wurms")]
    [InlineData(true, "Wurms")]
    [InlineData(true, "red shield")]
    public async Task ADepartedEntrantUsesItsLastControllerKeywordsColorAndSubtype(bool blink, string? protection)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, TargetingBearer(game.Alice, AnotherDragon));
        var target = (Permanent)game.Place(game.Carol, "Hill Giant");
        if (protection == "red shield")
            game.Services.Replacements.Register(new PreventAllDamageFromColoredSourcesToCreatureShield(target, ManaColor.Red));
        else if (protection is not null)
            target.AddAbility(new ProtectionAbility(protection));
        var dealer = game.Enter(game.Alice, Dragon(game.Alice));
        var oldObject = dealer.Ref;
        game.Services.Effects.Register(ControlEffects.Gain(dealer, game.Bob));
        game.Services.Effects.Register(ColorEffects.BecomesColors(dealer, [ManaColor.Red]));
        game.Services.Effects.Register(TypeEffects.AddSubtype(dealer, CardSubtype.Wurm));
        game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Lifelink"));
        game.Leave(dealer, ZoneType.Exile);
        if (blink) game.Services.Zones.MoveCard(dealer, ZoneType.Exile, ZoneType.Battlefield, game.Carol);
        game.Script(game.Alice).QueueTargets([target]);
        var damage = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        dealer.Ref.Should().NotBe(oldObject);
        if (protection is not null)
        {
            damage.Should().BeEmpty("the departed damage source had the protected quality");
            game.Bob.LifeTotal.Should().Be(20);
            return;
        }

        var hit = damage.Should().ContainSingle().Subject;
        hit.SourceCard.Should().BeSameAs(dealer);
        hit.ExplicitSource!.Object.Should().Be(oldObject);
        hit.DealingController.Should().BeSameAs(game.Bob);
        hit.WasDealtBy(dealer).Should().BeFalse("the event belongs to the previous permanent");
        game.Services.TurnState.WasDealtDamageBy(target.Ref, oldObject, combat: false).Should().BeTrue();
        game.Services.TurnState.WasDealtDamageBy(target.Ref, dealer.Ref, combat: false).Should().BeFalse();
        game.Players.Select(p => p.LifeTotal).Should().Equal(20, 22, 20);
    }

    [Fact]
    public async Task AGroupUsesTheAbilitysBearerAndController_AndReplacesEachHitOnce()
    {
        using var game = new TestGame(carol: new());
        var recipients = new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature)
            & ObjectFilter.YouControl & ObjectFilter.Other));
        var bearer = game.Place(game.Alice, BuildBearer(game.Alice, AnotherDragon, recipients));
        var first = (Permanent)game.Place(game.Alice, "Hill Giant");
        var second = (Permanent)game.Place(game.Alice, "Wall of Stone");
        var opposing = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var dealer = game.Enter(game.Alice, Dragon(game.Alice));
        game.Services.Effects.Register(ControlEffects.Gain(dealer, game.Bob));
        game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Lifelink"));
        var replaced = new List<object>();
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            applies: (intent, _) => ReferenceEquals(intent.Source, dealer),
            replace: (intent, _) =>
            {
                replaced.Add(intent.Target!);
                return intent with { Amount = intent.Amount + 1 };
            }));
        var damage = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        replaced.Should().BeEquivalentTo(new[] { first, second });
        damage.Should().HaveCount(2).And.OnlyContain(e => e.SourceCard == dealer && e.Amount == Damage + 1);
        bearer.MarkedDamage.Should().Be(0);
        opposing.MarkedDamage.Should().Be(0);
        game.Players.Select(p => p.LifeTotal).Should().Equal(20, 26, 20);
    }

    [Fact]
    public void AskingTheEntryConditionAboutNonmatchesAllocatesNothingForTheDealer()
    {
        using var game = new TestGame(carol: new());
        var bearer = game.Place(game.Alice, TargetingBearer(game.Alice, AnotherDragon));
        var trigger = bearer.Abilities.OfType<TriggeredAbility>().Single();
        var opponent = game.Place(game.Bob, Dragon(game.Bob));
        var bear = game.Place(game.Alice, "Grizzly Bears");
        CardMovedEvent[] misses =
        [
            new(bear, ZoneType.Stack, ZoneType.Battlefield),
            new(opponent, ZoneType.Stack, ZoneType.Battlefield),
            new(opponent, ZoneType.Battlefield, ZoneType.Graveyard),
        ];
        var matched = false;

        var bytes = AllocationMeasurement.MinimumBytes(() =>
        {
            for (var i = 0; i < 1000; i++)
            foreach (var miss in misses)
                matched |= trigger.Condition.Matches(miss, trigger);
        });

        matched.Should().BeFalse();
        bytes.Should().Be(0);
    }

    [Fact]
    public void UnchangedDepartureQualitiesReuseTheirSetsWithoutAllocation()
    {
        using var game = new TestGame(carol: new());
        var permanent = (Permanent)game.Place(game.Alice, "Lathliss, Dragon Queen");
        var copiable = CopyEffects.CopiableValuesOf(permanent).Spec.Values;
        var manaValue = permanent.GetEffectiveManaValue();
        DamageSourceCharacteristics snapshot = default;

        var bytes = AllocationMeasurement.MinimumBytes(() =>
        {
            for (var i = 0; i < 1000; i++)
                snapshot = game.Services.Effects.DamageCharacteristicsOf(permanent, copiable, manaValue);
        });

        snapshot.Types.Should().BeSameAs(copiable.Types);
        snapshot.Subtypes.Should().BeSameAs(copiable.Subtypes);
        snapshot.Supertypes.Should().BeSameAs(copiable.Supertypes);
        snapshot.Colors.Should().BeSameAs(copiable.Colors);
        snapshot.ManaValue.Should().Be(manaValue);
        bytes.Should().Be(0);
    }

    private static Permanent TargetingBearer(Player owner, TriggerDef when) =>
        BuildBearer(owner, when, new Affected.Target(0), Seq.Of(TargetSpec.AnyTarget()));

    private static Permanent BuildBearer(Player owner, TriggerDef when, Affected recipient, Seq<TargetSpec> targets = default) =>
        (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Entry damage fixture", "{G}", 0, 8)
            .WithAbility(new TriggeredAbilityDef(when,
                new EffectDef.DealDamage(recipient, QuantityDef.Of(Damage), new Affected.TriggeringPermanent()), targets)).Build(), owner);

    private static Permanent Dragon(Player owner) =>
        (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Dealer fixture", "{U}", 0, 8)
            .WithSubtype(CardSubtype.Dragon).Build(), owner);
}
