using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Players.Agents;

public sealed class ReturnToHandSacrificeActivationPolicyTests
{
    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void IngenuityEnginePaysForAnArtifactItCanSave(bool threatened, bool anotherArtifact, bool worth)
    {
        using var game = new TestGame();
        var engine = game.Place(game.Alice, "Ingenuity Engine", ZoneType.Battlefield);
        if (anotherArtifact) game.Place(game.Alice, "Ichor Wellspring", ZoneType.Battlefield);
        if (threatened)
            game.PushSpell(game.Bob, game.Game.CreateCard(game.Bob, "Shatterstorm"));
        game.AddMana(game.Alice, "1");

        var ability = engine.Abilities.OfType<ActivatedAbility>().Single();
        var context = game.Context();
        CreatureSacrificeActivationPolicy.WorthActivating(ability, game.Alice, game.Players).Should().Be(worth);
        var aim = CreatureSacrificeActivationPolicy.AimOf(new PriorityAction.ActivateAbility(ability, []), context);
        if (worth)
        {
            aim.Should().BeAssignableTo<Permanent>();
            aim.Should().NotBeSameAs(CreatureSacrificeActivationPolicy.Fodder(ability, game.Alice));
        }
        else
        {
            aim.Should().BeNull();
        }
    }
}
