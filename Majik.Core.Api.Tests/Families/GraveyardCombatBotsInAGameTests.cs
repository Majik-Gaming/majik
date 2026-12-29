using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class GraveyardCombatBotsInAGameTests
{
    [Theory]
    [InlineData(false, 3)]
    [InlineData(false, 4)]
    [InlineData(true, 3)]
    [InlineData(true, 4)]
    public async Task BothBotsAimUnholyHeatAtTheBiggestCreatureItCanKill(bool client, int types)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest"]);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 37))
            : new HeuristicBotAgent());
        var large = game.Place(game.Bob, "Colossal Dreadmaw");
        var small = game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Unholy Heat", ZoneType.Hand);
        game.Place(game.Alice, "Mountain");
        foreach (var card in new[] { "Forest", "Opt", "Grizzly Bears", "Mind Stone" }.Take(types))
            game.Place(game.Alice, card, ZoneType.Graveyard);
        var damage = game.Record<DamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        var victim = types == 4 ? large : small;
        var hit = Assert.Single(damage, hit => hit.SourceCard == spell);
        Assert.Same(victim, hit.TargetCard);
        Assert.Equal(types == 4 ? 6 : 2, hit.Amount);
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
    }

    /// <summary>CR 608.2c: below seven cards the spell does nothing, and with no opposing creature it only hurts its caster.</summary>
    [Theory]
    [InlineData(false, 6, true, false)]
    [InlineData(true, 6, true, false)]
    [InlineData(false, 7, true, true)]
    [InlineData(true, 7, true, true)]
    [InlineData(false, 7, false, false)]
    [InlineData(true, 7, false, false)]
    public async Task BothBotsCastSwirlingSandstormOnlyWhenItGainsThemSomething(bool client, int cards, bool opposing, bool casts)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest"]);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 37))
            : new HeuristicBotAgent());
        foreach (var name in new[] { "Hill Giant", "Grizzly Bears" }) game.Place(opposing ? game.Bob : game.Alice, name);
        var spell = game.Place(game.Alice, "Swirling Sandstorm", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Mountain");
        for (var i = 0; i < cards; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(casts ? ZoneType.Graveyard : ZoneType.Hand, spell.Zone);
    }

    [Theory]
    [InlineData("Deep-Sea Terror", 7, false)]
    [InlineData("Deep-Sea Terror", 7, true)]
    [InlineData("River Serpent", 5, false)]
    [InlineData("River Serpent", 5, true)]
    public async Task BothBotsAttackOnlyWhenTheGraveyardAllowsIt(string name, int threshold, bool client)
    {
        foreach (var count in new[] { threshold - 1, threshold })
        {
            var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest"], Life: 5);
            using var game = new TestGame(seat with { Life = 20 }, seat, seat, dave: seat);
            foreach (var player in game.Players)
                game.SetAgent(player, client
                    ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 37))
                    : new HeuristicBotAgent());
            var attacker = (Permanent)game.Place(game.Alice, name);
            attacker.ClearSummoningSickness();
            for (var i = 0; i < count; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);
            var attacks = game.Record<CreatureAttacksEvent>();

            await game.PlayOnAsync(game.Alice, 5, 5);

            Assert.Equal(count == threshold ? 1 : 0, attacks.Count(attack => ReferenceEquals(attack.Attacker, attacker)));
        }
    }
}
