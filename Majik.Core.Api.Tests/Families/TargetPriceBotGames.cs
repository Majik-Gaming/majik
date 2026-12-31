using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TargetPriceBotGames
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Luminous Rebuke", "1W", ZoneType.Graveyard, false)]
    [InlineData("Banish from Edoras", "2W", ZoneType.Exile, true)]
    public async Task TheBotUsesTheDiscountAndTheFourSeatGameFinishes(string name, string mana, ZoneType destination, bool client)
    {
        var foe = new TestSeat(Deck: ScenarioKit.Library[..1], Life: 8);
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library[..4], Life: 8),
            foe, foe, dave: foe, seed: 17);
        var tapped = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var untapped = game.Place(game.Carol, "Hill Giant");
        tapped.Tap();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            game.SetAgent(seat, Bot(seat, i % 2 == 0 ? client : !client, 17 + i));
        }
        using var faults = EngineDiagnostics.Collect();
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
        Assert.Equal(destination, tapped.Zone);
        Assert.Equal(ZoneType.Battlefield, untapped.Zone);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 14).WaitAsync(HangGuard.Bound);
        Assert.Empty(faults.Faults);
        Assert.Single(game.Players, player => !player.HasLost);
    }

    /// <summary>CR 601.2c, 601.2f: each bot begins a spell only when some target can be paid for: neither one whose only target is
    /// taxed past its mana, nor does it pass over one that is cheap enough for the target it has.</summary>
    [Theory]
    [InlineData(true, "Hill Giant", false, "4W", true)]
    [InlineData(false, "Hill Giant", false, "4W", true)]
    [InlineData(true, "Hill Giant", true, "2W", true)]
    [InlineData(false, "Hill Giant", true, "2W", true)]
    [InlineData(true, "Hill Giant", false, "2W", false)]
    [InlineData(false, "Hill Giant", false, "2W", false)]
    [InlineData(true, "Boreal Elemental", false, "4W", false)]
    [InlineData(false, "Boreal Elemental", false, "4W", false)]
    public async Task ABotBeginsOnlyWhatItsTargetsLetItPay(bool client, string target, bool tapped, string mana, bool casts)
    {
        using var game = NodePilot.Table.New(atLeast: 2);
        var creature = (Permanent)game.Place(game.Bob, target);
        if (tapped) creature.Tap();
        var spell = game.Place(game.Alice, "Ride's End", ZoneType.Hand);
        game.AddMana(game.Alice, mana);

        var action = await Bot(game.Alice, client, 5).ChoosePriorityActionAsync(game.Context(game.Alice));

        Assert.Equal(casts, action is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, spell));
    }

    private static IPlayerAgent Bot(Player player, bool client, int seed) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
        : new HeuristicBotAgent();
}
