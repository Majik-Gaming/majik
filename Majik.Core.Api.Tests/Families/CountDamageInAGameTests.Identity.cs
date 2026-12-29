using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CountDamageInAGameTests
{
    [Fact]
    public async Task CyclingCountsGoblinsOnBothSidesAndDealsDamageFromTheGraveyard()
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), carol: new(), dave: new());
        var card = game.Place(game.Alice, "Gempalm Incinerator", ZoneType.Hand);
        game.Place(game.Alice, "Goblin Sledder");
        game.Place(game.Bob, "Goblin Guide");
        var phased = Assert.IsAssignableFrom<Permanent>(game.Place(game.Carol, "Goblin Guide"));
        var target = game.Place(game.Players[3], "Wall of Stone");
        var hits = game.Record<DamageDealtEvent>();
        var cycling = Assert.Single(card.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Costs.OfType<DiscardSelfCost>().Any(cost => cost.Cycling));
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueueYesNo(true);
        game.AddMana(game.Alice, "{1}{R}");

        Assert.True(await game.ActivateAsync(game.Alice, cycling));
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        using (game.Game.EnterScope()) phased.SetPhasedStatus(new(game.Carol.Id));
        await game.ResolveAsync();

        var hit = Assert.Single(hits);
        Assert.Same(card, hit.SourceCard);
        Assert.Same(target, hit.TargetCard);
        Assert.Equal(2, hit.Amount);
        Assert.Single(game.Alice.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStolenRioterUsesItsOldControllerAndLifelink(bool returnBeforeResolution)
    {
        using var game = NewGame(4);
        var rioter = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Ruination Rioter"));
        using (game.Game.EnterScope()) rioter.ChangeController(game.Bob);
        game.Services.Effects.Register(AbilityEffects.Grant(rioter, "Lifelink"));
        var departed = rioter.Ref;
        game.Place(game.Alice, "Plains", ZoneType.Graveyard);
        game.Place(game.Bob, "Mountain", ZoneType.Graveyard);
        game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Bob).QueueTargets([game.Carol]);
        game.Script(game.Bob).QueueYesNo(true);
        game.Leave(rioter, ZoneType.Graveyard);
        if (returnBeforeResolution)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(rioter, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
            Assert.NotEqual(departed, rioter.Ref);
            Assert.False(rioter.HasEffectiveKeyword("Lifelink"));
        }
        await game.ResolveAsync();

        var hit = Assert.Single(hits);
        Assert.Same(rioter, hit.SourceCard);
        Assert.Equal(departed, hit.ExplicitSource?.Object);
        Assert.Same(game.Carol, hit.TargetPlayer);
        Assert.Equal(2, hit.Amount);
        Assert.Equal(22, game.Bob.LifeTotal);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task APhasedOutTargetMakesTheSharedDrainFail()
    {
        using var game = NewGame(4);
        var target = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Wall of Stone"));
        game.Place(game.Alice, "Swamp");
        var spell = GeneratedSpell(game, "Tendrils of Corruption");
        var hits = game.Record<DamageDealtEvent>();
        var lifeBefore = game.Alice.LifeTotal;
        game.AddMana(game.Alice, "{3}{B}");
        Assert.True(await game.CastAsync(game.Alice, spell, target));
        using (game.Game.EnterScope()) target.SetPhasedStatus(new(game.Bob.Id));
        await game.ResolveAsync();

        Assert.Empty(hits);
        Assert.Equal(lifeBefore, game.Alice.LifeTotal);
    }
}
