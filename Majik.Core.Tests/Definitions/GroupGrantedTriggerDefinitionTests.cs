using FluentAssertions;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>Shapes a static ability that gives a quoted ability refuses (CR 113.6, 613.1f, 613.8).</summary>
public sealed class GroupGrantedTriggerDefinitionTests
{
    private static readonly TriggeredAbilityDef Draws = new(new TriggerDef.AttacksSelf(),
        new EffectDef.Draw(new QuantityDef.Fixed(1)));

    [Theory]
    [InlineData("two quotes")]
    [InlineData("reads abilities")]
    [InlineData("reads power")]
    [InlineData("activated from graveyard")]
    public void AGroupFrameItCannotApplyIsRefused(string shape)
    {
        using var game = new TestGame();
        ObjectFilter filter = shape switch
        {
            "reads abilities" => ObjectFilter.Is(CardType.Creature) & ObjectFilter.HasKeyword("Flying"),
            "reads power" => ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(3),
            _ => ObjectFilter.Is(CardType.Creature),
        };
        AbilityDef[] given = shape switch
        {
            "two quotes" => [Draws, Draws],
            "activated from graveyard" => [new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{1}")), default,
                new EffectDef.Draw(new QuantityDef.Fixed(1)), TimingDef.AnyTime) { ActivatedFrom = ZoneType.Graveyard }],
            _ => [Draws],
        };
        var card = CardDefinition.Creature("Fixture Granter", "{2}", 1, 1)
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents(filter),
                new LayerPart.Abilities(new AbilityChange.AddAbilities([.. given])))))
            .Build();

        var build = () => DefinitionBuild.Build(card, game.Alice);

        build.Should().Throw<NotSupportedException>();
    }
}
