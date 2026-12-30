using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

public sealed class HeartfireHeroCardTests
{
    [Fact]
    public void ADeathEffectWithNoOpponentsDealsNoDamage()
    {
        var controller = new Player("Controller", 20);
        var observer = new Player("Observer", 20);
        var card = NamedCardFactory.Create("Heartfire Hero", controller);
        var dies = Assert.Single(card.Abilities.OfType<TriggeredAbility>(), ability =>
            ability.Definition?.When is Majik.Core.Definitions.TriggerDef.DiesSelf);
        foreach (var effect in dies.Effects) effect.Execute();
        Assert.Equal(20, controller.LifeTotal);
        Assert.Equal(20, observer.LifeTotal);
    }
}
