using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Effects;

/// <summary>
/// #5204 — granted abilities: "you" in them is the bearer's controller (CR 109.5,
/// 113.8). The real games are <c>GrantedAbilitiesFollowControlInAGameTests</c>.
/// </summary>
public sealed class GrantedAbilitiesFollowControlTests
{
    /// <summary>Kaldra Compleat's "Whenever this creature deals combat damage
    /// to a creature" is the equipped creature's ability, so its controller's,
    /// not the Equipment's (CR 113.7).</summary>
    [Fact]
    public void KaldrasGrantedTrigger_IsTheEquippedCreatures()
    {
        var game = new TestGame();
        var kaldra = (Permanent)game.Place(game.Alice, "Kaldra Compleat");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        kaldra.AttachTo(bears);
        game.Services.Effects.SyncAbilityGrants();

        var trigger = bears.Abilities.OfType<TriggeredAbility>().Should().ContainSingle().Subject;
        trigger.Source.Should().BeSameAs(bears);
        trigger.Controller.Should().BeSameAs(game.Bob);
        bears.SetController(game.Alice);
        trigger.Controller.Should().BeSameAs(game.Alice);
    }

    [Fact]
    public void AGrant_WhoseAbilityHasAnotherSource_IsRefused()
    {
        var game = new TestGame();
        var other = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var grant = AbilityEffects.Gains(bears, GrantedAbility.Triggered("x",
            _ => new TriggeredAbility(other, game.Alice, Triggers.OnDies(other))));

        var register = () => { game.Services.Effects.Register(grant); grant.Sync(); };

        register.Should().Throw<InvalidOperationException>().WithMessage("*must have it as its source*");
    }

    /// <summary>The granted death trigger's "you create a Treasure token" is the
    /// player the resolving ability belongs to, not Fake Your Own Death's
    /// caster.</summary>
    [Fact]
    public async Task FakeYourOwnDeathsTreasure_IsTheCreaturesControllers()
    {
        var game = new TestGame();
        var bears = (Creature)game.Place(game.Bob, "Grizzly Bears");

        FakeYourOwnDeathFactory.Resolve(game.Alice, bears, o => o, game.Services.Zones);
        var trigger = bears.Abilities.OfType<TriggeredAbility>().Single();
        await trigger.ResolveAsync(null, null);

        game.Bob.Zones.Battlefield.GetCards().Should().Contain(c => c.Name == "Treasure Token");
        game.Alice.Zones.Battlefield.GetCards().Should().NotContain(c => c.Name == "Treasure Token");
    }
}
