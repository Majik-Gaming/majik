using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

public sealed class StormbreathDragonFactoryTests
{
    [Fact]
    public void TheOriginalFactoryEntryPointBuildsThePrintedDefinition()
    {
        var owner = new Player("Alice", 20);
        var dragon = StormbreathDragonFactory.Create(owner);

        dragon.Name.Should().Be("Stormbreath Dragon");
        dragon.Power.Should().Be(4);
        dragon.Toughness.Should().Be(4);
        dragon.ManaCost.Should().Be("{3}{R}{R}");
        dragon.HasSubtype(CardSubtype.Dragon).Should().BeTrue();
        dragon.Owner.Should().BeSameAs(owner);
        dragon.Controller.Should().BeSameAs(owner);
        dragon.Abilities.OfType<KeywordAbility>().Select(ability => ability.Keyword)
            .Should().Contain(["Flying", "Haste"]);
        Protection.HasProtectionFromColor(dragon, ManaColor.White).Should().BeTrue();
        Protection.HasProtectionFromColor(dragon, ManaColor.Blue).Should().BeFalse();
        dragon.IsMonstrous.Should().BeFalse();

        var activation = dragon.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Which;
        activation.Label.Should().Be("{5}{R}{R}: Monstrosity 3.");
        activation.Definition.Should().BeOfType<ActivatedAbilityDef>().Which.Effect.Should().Be(new EffectDef.Monstrosity(3));
        var trigger = dragon.Abilities.OfType<TriggeredAbility>().Should().ContainSingle().Which;
        var frame = trigger.Program.Should().BeOfType<TriggerProgram.FrameProgram>().Which.Frame;
        frame.When.Should().BeOfType<TriggerDef.BecomesMonstrousSelf>();
        frame.Effect.Should().BeOfType<EffectDef.DealDamageByOpponentsHandSize>();
    }
}
