using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>Both bots cast the sweeps in seeded games of four and hit the player whose creatures they take.</summary>
public sealed class GroupSweepsInAFourBotGameTests
{
    [Theory]
    [InlineData("Simoon", "Mountain,Forest", false)]
    [InlineData("Simoon", "Mountain,Forest", true)]
    [InlineData("Radiant Flames", "Mountain,Plains,Island", false)]
    [InlineData("Radiant Flames", "Mountain,Plains,Island", true)]
    [InlineData("Kaervek's Hex", "Swamp,Swamp,Swamp,Swamp", false)]
    [InlineData("Kaervek's Hex", "Swamp,Swamp,Swamp,Swamp", true)]
    public async Task ABotCastsTheSweepAtTheOtherSideInAGameOfFour(string name, string lands, bool client)
    {
        const int seed = 91;
        var seat = new TestSeat(Deck: Enumerable.Repeat("Wastes", 12).ToArray());
        using var game = new TestGame(seat, seat, seat, seed, dave: seat, playersGame: true);
        for (var i = 0; i < game.Players.Count; ++i)
        {
            var player = game.Players[i];
            game.SetAgent(player, (i % 2 == 0) == client
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
        }

        var sweep = game.Place(game.Alice, name, ZoneType.Hand);
        foreach (var land in lands.Split(',')) game.Place(game.Alice, land);
        var theirs = new[] { "First", "Second", "Third" }.Select(creature => (Permanent)game.Place(game.Carol,
            DefinitionBuild.Build(CardDefinition.Creature(creature, "{G}", 1, 1).Build(), game.Carol))).ToArray();
        var casts = game.Record<SpellCastEvent>();
        var hits = game.Record<DamageDealtEvent>();

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 4).WaitAsync(HangGuard.Bound);

        Assert.Contains(casts, cast => cast.Spell.Card == sweep);
        Assert.Equal(theirs.Length,
            hits.Where(hit => hit.SourceCard == sweep).Select(hit => hit.TargetCard).Intersect(theirs).Count());
        Assert.All(theirs, creature => Assert.NotEqual(ZoneType.Battlefield, creature.Zone));
    }
}
