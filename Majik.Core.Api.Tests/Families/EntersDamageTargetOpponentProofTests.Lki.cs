using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EntersDamageTargetOpponentProofTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public async Task ADepartedLandUsesItsOwnLifelinkAndController(bool blinkBeforeStacking, bool oldObjectHasLifelink)
    {
        using var game = new TestGame(carol: new());
        var fixture = CardDefinition.Land("Fixture Desert")
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(),
                new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(1)),
                Seq.Of(TargetSpec.Opponent())))
            .Build();
        var land = (Permanent)DefinitionBuild.Build(fixture, game.Alice);
        var damage = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueueTargets([game.Carol]);
        game.Script(game.Bob).QueueTargets([game.Carol]);
        game.Place(game.Alice, land, ZoneType.Hand);
        game.Services.Zones.MoveCard(land, ZoneType.Hand, ZoneType.Battlefield, game.Bob);
        var departed = land.Ref;
        if (oldObjectHasLifelink) game.Services.Effects.Register(AbilityEffects.Grant(land, "Lifelink"));
        land.HasEffectiveKeyword("Lifelink").Should().Be(oldObjectHasLifelink);
        var fired = new List<ObjectRef?>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility trigger) fired.Add(trigger.SourceObject);
        });

        void Blink()
        {
            game.Leave(land, ZoneType.Exile);
            game.Services.Zones.MoveCard(land, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            land.Ref.Should().NotBe(departed);
            land.HasEffectiveKeyword("Lifelink").Should().BeFalse();
            if (!oldObjectHasLifelink) game.Services.Effects.Register(AbilityEffects.Grant(land, "Lifelink"));
        }

        if (blinkBeforeStacking) Blink();
        else game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>().Which.SourceObject.Should().Be(departed);
            Blink();
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();

        fired.Should().BeEquivalentTo(new ObjectRef?[] { departed, land.Ref });
        damage.Should().HaveCount(2).And.OnlyContain(e =>
            e.SourceCard == land && e.TargetPlayer == game.Carol && e.Amount == 1 && e.DamageType == DamageType.Ability);
        game.Players.Select(p => p.LifeTotal).Should().Equal(oldObjectHasLifelink ? 20 : 21, oldObjectHasLifelink ? 21 : 20, 18);
    }
}
