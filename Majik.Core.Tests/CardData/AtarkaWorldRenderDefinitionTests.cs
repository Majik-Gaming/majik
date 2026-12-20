using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Xunit;
using Majik.TestSupport;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData;

/// <summary>Checks the printed characteristics and the shared declaration condition on the named definition.</summary>
[Trait("Color", "R")]
public class AtarkaWorldRenderDefinitionTests : IDisposable
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    private Creature MakeDragon(Player owner, string name = "Shivan Dragon")
    {
        var c = new Creature(name, "{4}{R}{R}", 5, 5, subtypes: new[] { CardSubtype.Dragon });
        c.SetOwner(owner);
        c.SetController(owner);
        _game.Place(owner, c);
        return c;
    }

    private Creature MakeNonDragon(Player owner, string name = "Grizzly Bears")
    {
        var c = new Creature(name, "{1}{G}", 2, 2, subtypes: new[] { CardSubtype.Bear });
        c.SetOwner(owner);
        c.SetController(owner);
        _game.Place(owner, c);
        return c;
    }

    private static TriggeredAbility GetAttackTrigger(Creature c) =>
        c.Abilities.OfType<TriggeredAbility>()
            .Single(t => t.Condition is EventTriggerCondition<CreatureAttacksEvent>);

    [Fact]
    public void Identity_NameTypeCostPT()
    {
        var c = (Creature)_game.Game.CreateCard(_alice, "Atarka, World Render");

        c.Name.Should().Be("Atarka, World Render");
        c.ManaCost.Should().Be("{5}{R}{G}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        c.HasSubtype(CardSubtype.Elder).Should().BeFalse();
        c.HasSubtype(CardSubtype.Dragon).Should().BeTrue();
        c.BasePower.Should().Be(6);
        c.BaseToughness.Should().Be(4);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }
    [Fact]
    public void HasFlyingAndTrampleKeywords()
    {
        var c = (Creature)_game.Game.CreateCard(_alice, "Atarka, World Render");
        var keywords = c.Abilities.OfType<KeywordAbility>().Select(k => k.Keyword).ToList();
        keywords.Should().Contain("Flying");
        keywords.Should().Contain("Trample");
    }

    [Fact]
    public void AttackTrigger_MatchesDragonControllerYouControl()
    {
        var atarka = (Creature)_game.Game.CreateCard(_alice, "Atarka, World Render");
        _game.Place(_alice, atarka);

        var trigger = GetAttackTrigger(atarka);

        // Self-attack: fires (Atarka is a Dragon Alice controls).
        trigger.IsTriggered(new CreatureAttacksEvent(atarka, _bob)).Should().BeTrue(
            "Atarka's own attack matches 'a Dragon you control attacks'.");

        // Another Dragon Alice controls: fires.
        var alliedDragon = MakeDragon(_alice);
        trigger.IsTriggered(new CreatureAttacksEvent(alliedDragon, _bob)).Should().BeTrue(
            "Another Dragon you control matches the trigger.");
    }

    [Fact]
    public void AttackTrigger_DoesNotMatchNonDragonAttacker()
    {
        var atarka = (Creature)_game.Game.CreateCard(_alice, "Atarka, World Render");
        _game.Place(_alice, atarka);

        var trigger = GetAttackTrigger(atarka);

        var bear = MakeNonDragon(_alice);
        trigger.IsTriggered(new CreatureAttacksEvent(bear, _bob)).Should().BeFalse(
            "non-Dragon attackers do not match the trigger.");
    }

    [Fact]
    public void AttackTrigger_DoesNotMatchOpponentControlledDragon()
    {
        var atarka = (Creature)_game.Game.CreateCard(_alice, "Atarka, World Render");
        _game.Place(_alice, atarka);

        var trigger = GetAttackTrigger(atarka);

        var oppDragon = MakeDragon(_bob);
        trigger.IsTriggered(new CreatureAttacksEvent(oppDragon, _alice)).Should().BeFalse(
            "an opponent-controlled Dragon attacking does not match (CR 109.5 'you').");
    }
    public void Dispose() => _game.Dispose();
}
