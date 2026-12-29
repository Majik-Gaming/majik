using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// CR 601.2g, 605.3a, 613. A sacrifice that can end an effect makes only the permanents that effect reaches
/// depend on the order. The lands beside them stay one decision, and a price out of reach is refused without a search.
/// </summary>
public sealed class ManaPaymentMaterialScopeTests
{
    private static readonly string[] Lands = ["Forest", "Mountain", "Swamp", "Island", "Plains"];
    private static readonly string[] Bodies = ["Goblin Guide", "Elvish Visionary", "Grizzly Bears"];

    [Theory]
    [InlineData("none", 10)]
    [InlineData("none", 30)]
    [InlineData("stolen", 10)]
    [InlineData("stolen", 30)]
    [InlineData("lent", 10)]
    [InlineData("lent", 30)]
    [InlineData("Purphoros, God of the Forge", 10)]
    [InlineData("Bello, Bard of the Brambles", 30)]
    public void ManyLandsBesideAnAltarNeedFewStates(string effect, int lands)
    {
        foreach (var over in new[] { 1, 4, 7, 14 })
        {
            using var game = new TestGame();
            for (var i = 0; i < lands; i++) game.Place(game.Alice, Lands[i % Lands.Length]);
            var bodies = Enumerable.Range(0, 8).Select(i => (Permanent)game.Place(game.Alice, Bodies[i % Bodies.Length])).ToArray();
            game.Place(game.Alice, "Phyrexian Altar");
            if (effect is "stolen" or "lent") Guest(game, bodies[0], effect == "stolen");
            else if (effect != "none") game.Place(game.Alice, effect);

            var spell = game.Place(game.Alice, new Artifact("Payment fixture", $"{{{lands + over - 2}}}{{R}}{{B}}"), ZoneType.Hand);
            using var faults = EngineDiagnostics.Collect();
            ManaPaymentResolver.ResetSearchStates();

            Assert.Equal(over < 14, TestPayments.CanPayCast(game.Alice, spell));
            Assert.InRange(ManaPaymentResolver.OrderedSearchStatesTotal, 0, over < 14 ? 40 : 0);
            Assert.Empty(faults.Faults);
        }
    }

    [Fact]
    public void SeededBoardsWithChangingChoicesAgreeWithTheSearchOverEveryOrder()
    {
        string[] sources = ["Phyrexian Altar", "Phyrexian Tower", "Skirk Prospector", "Springleaf Drum", "Heritage Druid", "Thermopod", "Relic of Legends"];
        string[] bodies = ["Grizzly Bears", "Llanowar Elves", "Mogg Fanatic", "Ornithopter", "Goblin Guide"];
        string[] effects = ["Purphoros, God of the Forge", "Bello, Bard of the Brambles", "Caged Sun", "Urborg, Tomb of Yawgmoth"];
        string[] costs = ["{R}", "{2}", "{B}{B}", "{1}{R}{R}", "{4}", "{G}{G}{G}", "{2}{B}{B}", "{R}{R}{R}", "{5}", "{U}{B}{R}", "{6}"];
        var random = new System.Random(7453);
        var payable = 0;
        for (var board = 0; board < 200; board++)
        {
            using var game = new TestGame();
            game.SetTurn(game.Alice, turn: 2);
            string One(string[] from) => from[random.Next(from.Length)];
            List<string> names = [One(sources)];
            if (random.Next(2) == 0) names.Add(One(sources));
            for (var i = random.Next(4); i > 0; i--) names.Add(One(Lands));
            for (var i = random.Next(1, 4); i > 0; i--) names.Add(One(bodies));
            if (random.Next(2) == 0) names.Add(One(effects));
            var placed = names.Select(name => (Permanent)game.Place(game.Alice, name)).ToArray();
            foreach (var card in placed) if (random.Next(6) == 0) card.Tap();
            var stolen = random.Next(2) == 0;
            Guest(game, placed[random.Next(placed.Length)], stolen);
            var cost = One(costs);
            var spell = game.Place(game.Alice, new Artifact("Payment fixture", cost), ZoneType.Hand);

            bool expected;
            using (ManaPaymentResolver.WithoutPlainPhase())
            using (ManaPaymentResolver.WithoutGrouping()) expected = TestPayments.CanPayCast(game.Alice, spell);
            Assert.True(expected == TestPayments.CanPayCast(game.Alice, spell),
                $"board {board}, {cost}, {(stolen ? "stolen" : "lent")} guest: {string.Join(", ", names)}");
            if (expected) payable++;
        }
        Assert.InRange(payable, 40, 160);
    }

    private static void Guest(TestGame game, Permanent keeper, bool stolen)
    {
        var guest = (Permanent)game.Place(stolen ? game.Bob : game.Alice, "Hill Giant");
        game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(guest, stolen ? game.Alice : game.Bob, keeper));
    }
}
