using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class StandingRulesAtFourSeatsInAGameTests(ITestOutputHelper output)
{
    [Fact]
    public async Task BothBotAgentsFinishASeededGameWithAllSevenDefinitions()
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Island", 20).ToArray(), Life: 4);
        using var game = new TestGame(seat, seat, seat, dave: seat, seed: 131, playersGame: true);
        var map = (Permanent)game.Place(game.Bob, "Expedition Map");
        var aura = (Permanent)game.Place(game.Alice, "Bound in Gold", ZoneType.Hand);
        game.AddMana(game.Alice, "{2}{W}");
        Assert.True(await game.CastAsync(game.Alice, aura, map));
        await game.ResolveAsync();
        Assert.Same(map, aura.AttachedTo);

        foreach (var (player, index) in game.Players.Select((player, index) => (player, index)))
        {
            game.SetAgent(player, index % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 131 + index))
                : new HeuristicBotAgent());
        }

        await game.EnterAsync(game.Alice, "Pithing Needle");
        await game.EnterAsync(game.Alice, "Cursed Totem");
        await game.EnterAsync(game.Alice, "Defense Grid");
        await game.EnterAsync(game.Alice, "Gratuitous Violence");
        await game.EnterAsync(game.Alice, "Vorinclex, Monstrous Raider");
        await game.EnterAsync(game.Alice, "Innkeeper's Talent");
        var attacker = (Permanent)game.Place(game.Alice, "Air Elemental");
        attacker.ClearSummoningSickness();

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 12).WaitAsync(HangGuard.Bound);

        Assert.Equal(game.Alice, Assert.Single(game.Players, player => !player.HasLost));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void ManaChecksWithFourLocksStayWithinTheAllocationBudget(int sources)
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var abilities = Enumerable.Range(0, sources).Select(_ => game.Place(game.Alice, "Sol Ring"))
            .Select(card => Assert.Single(card.Abilities.OfType<IManaAbility>())).ToArray();
        const int rounds = 64;
        var checkedSources = 0;

        void OfferRound()
        {
            checkedSources = 0;
            for (var round = 0; round < rounds; round++)
            foreach (var ability in abilities)
                if (!ActivatedAbilityRestrictions.IsManaAbilityRestricted(ability)) checkedSources++;
        }

        var before = AllocationMeasurement.MeasureBytes(OfferRound);
        for (var source = 0; source < 4; source++) game.Place(game.Bob, "Cursed Totem");
        var after = AllocationMeasurement.MeasureBytes(OfferRound);
        Assert.Equal(rounds * sources, checkedSources);
        output.WriteLine($"{sources} candidates, {rounds} rounds, zero locks {before.ObservedBytes} bytes, four locks {after.ObservedBytes} bytes.");
        after.AtMost(before.ObservedBytes + rounds * sources * 32L + 512, "The same sources remain available under creature locks.");
    }
}
