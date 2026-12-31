using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class CreatedTokensReleaseRulesTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MidnightMayhemGrantsAbilitiesToGremlinsPresentWhenItResolves(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var old = PutGremlin(game, you, "Old Gremlin");
        var opponent = PutGremlin(game, game.Bob, "Opponent Gremlin");
        var spell = game.Place(you, "Midnight Mayhem", ZoneType.Hand);
        game.AddMana(you, "CCRW");
        var moves = game.Record<CardMovedEvent>();
        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync();

        var created = TokensMade(moves);
        Assert.Equal(3, created.Length);
        var late = PutGremlin(game, you, "Late Gremlin");
        foreach (var keyword in new[] { "Menace", "Lifelink", "Haste" })
        {
            Assert.True(old.HasEffectiveKeyword(keyword));
            Assert.False(opponent.HasEffectiveKeyword(keyword));
            Assert.False(late.HasEffectiveKeyword(keyword));
            Assert.All(created, token => Assert.True(token.HasEffectiveKeyword(keyword)));
        }
        Assert.All(created, token =>
        {
            Assert.Equal((1, 1), token.PrintedPowerToughness);
            Assert.True(token.HasSubtype(CardSubtype.Gremlin));
        });

        // Rules 611.2c and 702.10: the set is fixed as the spell resolves, and its new tokens may attack now.
        var attacks = game.Record<CreatureAttacksEvent>();
        game.Script(you).QueueAttackers(new CombatPlan(created.Select(token => new AttackerDeclaration(token, game.Bob)).ToArray()));
        await game.PlayOnAsync(you, turn: 1, lastTurn: 1);
        Assert.Equal(created.Length, attacks.Count);
        Assert.All(created, token => Assert.False(token.HasEffectiveKeyword("Haste")));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MournersSurpriseMakesAnOptionalReturnAndGivesTheTokenItsOwnAbility(int seats)
    {
        foreach (var returnCreature in new[] { false, true })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            var dead = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
            var friendly = (Permanent)game.Place(you, "Hill Giant");
            var other = (Permanent)game.Place(game.Bob, "Hill Giant");
            var spell = game.Place(you, "Mourner's Surprise", ZoneType.Hand);
            game.AddMana(you, "CB");
            game.Script(you).QueueTargets(returnCreature ? [dead] : []);
            var moves = game.Record<CardMovedEvent>();
            Assert.True(await game.CastAsync(you, spell));
            await game.ResolveAsync();

            Assert.Equal(returnCreature ? ZoneType.Hand : ZoneType.Graveyard, dead.Zone);
            var token = Assert.Single(TokensMade(moves));
            Assert.Equal((1, 1), token.PrintedPowerToughness);
            Assert.True(token.HasSubtype(CardSubtype.Mercenary));
            var boost = Assert.Single(token.EffectiveAbilities.OfType<ActivatedAbility>());
            Assert.False(await game.ActivateAsync(you, boost, friendly)); // Rule 302.6.
            Assert.False(token.IsTapped);
            token.ChangeController(game.Bob);
            token.ClearSummoningSickness();

            game.SetTurn(you, StepStateType.PreCombatMain, turn: 2);
            Assert.False(await game.ActivateAsync(game.Bob, boost));
            game.SetTurn(game.Bob, StepStateType.PreCombatMain, turn: 3);
            game.Script(game.Bob).QueueTargets([other]);
            Assert.True(await game.ActivateAsync(game.Bob, boost));
            Assert.DoesNotContain(friendly, Assert.Single(game.Script(game.Bob).TargetRequestsSeen).LegalCandidates);
            Assert.True(token.IsTapped);
            await game.ResolveAsync();
            Assert.Equal((4, 3), (other.GetEffectivePower(), other.GetEffectiveToughness()));
            Assert.Equal(3, friendly.GetEffectivePower());
        }
    }

    private static Permanent[] TokensMade(IEnumerable<CardMovedEvent> moves) =>
        [.. moves.Where(move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true })
            .Select(move => (Permanent)move.Card)];

    private static Permanent PutGremlin(TestGame game, Player controller, string name) =>
        game.Place(controller, new Creature(name, "{R}", 1, 1, subtypes: [CardSubtype.Gremlin]));
}
