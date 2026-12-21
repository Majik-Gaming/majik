using Majik.Core.Abilities;
using Majik.Core.CardData.Defined.Generated;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

// The shipped card as a player gets it: cast, both printed triggers together, in a game that refuses unproved cards.
public sealed class VengefulAncestorInAGameTests
{
    private static readonly string[] Mountains = [.. Enumerable.Repeat("Mountain", 20)];

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task TheCastCreatureGoadsAndTheGoadedAttackerTakesOneDamageFromItself(int seats)
    {
        TestSeat Seat() => new(Deck: Mountains);
        using var game = new TestGame(Seat(), Seat(), seats > 2 ? Seat() : null, dave: seats > 3 ? Seat() : null,
            playersGame: true);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Mountain");
        var victim = game.Place(game.Bob, new Creature("Victim", "", 2, 2));
        victim.ClearSummoningSickness();
        var ancestor = game.Place(game.Alice, VengefulAncestor.CardName, ZoneType.Hand);
        var hits = game.Record<DamageDealtEvent>();
        var attacks = game.Record<CreatureAttacksEvent>();

        game.Script(game.Alice).QueueTargets([victim]);
        Assert.True(await game.CastAsync(game.Alice, ancestor));
        await game.ResolveAsync();
        var bearer = Assert.IsAssignableFrom<Permanent>(ancestor);
        Assert.Equal(ZoneType.Battlefield, bearer.Zone);
        Assert.Equal(new[] { game.Alice.Id }, game.Game.GoaderIdsInTurnOrder(victim));
        var abilities = bearer.Abilities.OfType<TriggeredAbility>().ToList();
        Assert.Equal(2, abilities.Count);

        var defender = seats > 2 ? game.Carol : game.Alice;
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(victim, defender)]));
        var life = game.Bob.LifeTotal;
        await game.RunTurnAsync(game.Bob);

        var declared = Assert.Single(attacks);
        Assert.Same(defender, declared.DefendingPlayer);
        var own = Assert.Single(hits, hit => ReferenceEquals(hit.TargetPlayer, game.Bob));
        Assert.Same(victim, own.SourceCard);
        Assert.Equal(1, own.Amount);
        Assert.Equal(DamageType.Ability, own.DamageType);
        Assert.Equal(life - 1, game.Bob.LifeTotal);

        // Its own attack goads it after it was declared, so that declaration deals nothing.
        hits.Clear();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(bearer, game.Bob)]));
        game.Script(game.Alice).QueueTargets([bearer]);
        var aliceLife = game.Alice.LifeTotal;
        await game.RunTurnAsync(game.Alice, 3);
        Assert.Equal(new[] { game.Alice.Id }, game.Game.GoaderIdsInTurnOrder(bearer));
        Assert.DoesNotContain(hits, hit => hit.DamageType == DamageType.Ability);
        Assert.Equal(aliceLife, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("Flying", true)]
    [InlineData("Reach", true)]
    public void OnlyAFlyingOrReachingCreatureCanBlockIt(string? keyword, bool canBlock)
    {
        using var game = new TestGame(playersGame: true);
        var ancestor = (Permanent)game.Place(game.Alice, VengefulAncestor.CardName);
        var definition = CardDefinition.Creature("Blocker", "", 2, 2);
        if (keyword is not null) definition.WithKeyword(keyword);
        var blocker = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(definition.Build(), game.Bob));
        Assert.Equal(canBlock, BlockLegality.CanBlock(blocker, ancestor, game.Services.Effects));
    }
}
