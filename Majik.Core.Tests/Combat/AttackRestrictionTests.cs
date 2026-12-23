using FluentAssertions;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Creature = Majik.Core.Cards.Creature;
using Planeswalker = Majik.Core.Cards.Planeswalker;
using Majik.TestSupport;

public class AttackRestrictionTests
{
    private readonly TestGame _game = new(carol: new());
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    [Fact]
    public void GhostlyPrison_CostsTwoForEachCreatureAttackingItsController()
    {
        var bear = _game.Place(_alice, new Creature("Bear", "1G", 2, 2)
        { Owner = _alice, Controller = _alice });

        var restriction = PayPerAttackerRestriction.FlatMana(_bob, ManaCost.Parse("2"));
        var reg = new AttackRestrictionRegistry();
        reg.Register(restriction);

        reg.CostToAttack(bear, _bob).Should().Be(2);
    }

    [Fact]
    public void GhostlyPrison_DoesNotAffectAttacksOnOtherPlayers()
    {
        var carl = _game.Carol;
        var bear = _game.Place(_alice, new Creature("Bear", "1G", 2, 2)
        { Owner = _alice, Controller = _alice });

        var restriction = PayPerAttackerRestriction.FlatMana(_bob, ManaCost.Parse("2"));
        var reg = new AttackRestrictionRegistry();
        reg.Register(restriction);

        reg.CostToAttack(bear, carl).Should().Be(0);
    }

    // CR 508.1h — every cost in force on one attacker adds up.
    [Fact]
    public void TheCostsOfSeveralRestrictions_AddUp()
    {
        var bear = _game.Place(_alice, new Creature("Bear", "1G", 2, 2)
        { Owner = _alice, Controller = _alice });
        var reg = new AttackRestrictionRegistry();
        reg.Register(PayPerAttackerRestriction.FlatMana(_bob, ManaCost.Parse("2")));
        reg.Register(PayPerAttackerRestriction.FlatMana(_bob, ManaCost.Parse("1")));

        reg.CostToAttack(bear, _bob).Should().Be(3);
    }
}
