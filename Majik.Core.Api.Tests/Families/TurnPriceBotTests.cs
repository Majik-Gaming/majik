using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 702.76, 702.117, 702.173, 702.190. Both bots wait for the cheaper price, use it, and keep an attacker that wins.</summary>
public sealed class TurnPriceBotTests
{
    private const string Prowler = "Woodland Changeling", Fortune = "Thieves' Fortune", Harlequin = "Merciless Harlequin";
    private const string Ninja = "Splinter, Hamato Yoshi", Karai = "Karai's Technique", Technique = "Donatello's Technique";

    private static IPlayerAgent Bot(TestGame game, Players.Player player, bool client) => client
        ? new BotPlayerAgent(player, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 7588))
        : new HeuristicBotAgent(altCostProbe: AlternativeCostProbeRegistry.CreateDefault());

    public static TheoryData<bool, int, string[], string[], string, string[]> Turns()
    {
        (string[] Board, string[] Hand, string Defender, string[] Casts)[] rows =
        [
            // The printed price is payable from the start and would be paid first.
            (["Island", "Island", "Island", Prowler], [Fortune], "", [$"{Fortune}: Prowl"]),
            (["Swamp", "Swamp", "Swamp", Prowler], [Harlequin], "Serra Angel", [$"{Harlequin}: printed"]),
            // The attack was blocked: the spell isn't lost.
            (["Island", "Island", "Island", Prowler], [Fortune], "Serra Angel", [$"{Fortune}: printed"]),
            (["Mountain", "Mountain", "Mountain"], ["Boulder Salvo", "Shock"], "Hill Giant", ["Shock: printed", "Boulder Salvo: Surge"]),
            (["Swamp", "Swamp", "Swamp", "Plains", "Elvish Visionary"], ["Foot Ninjas"], "", ["Foot Ninjas: Sneak"]),
            (["Island", "Memnite"], [Technique], "", [$"{Technique}: Sneak", "Memnite: printed"]),
            (["Island", "Colossal Dreadmaw"], [Technique], "", []),
            (["Swamp", "Colossal Dreadmaw"], [Ninja], "", []),
            // The only creature to aim at is the one that goes back.
            (["Swamp", "Plains", "Memnite"], [Karai], "", []),
            (["Swamp", "Hill Giant"], [Ninja], "life 3", []),
            (["Swamp", "Blight Mamba"], [Ninja], "poison 9", []),
        ];
        var data = new TheoryData<bool, int, string[], string[], string, string[]>();
        foreach (var client in new[] { false, true })
            foreach (var seats in new[] { 2, 4 })
                foreach (var row in rows) data.Add(client, seats, row.Board, row.Hand, row.Defender, row.Casts);
        return data;
    }

    [Theory]
    [MemberData(nameof(Turns))]
    public async Task AWholeTurn(bool client, int seats, string[] board, string[] hand, string defender, string[] casts)
    {
        string[] library = ["Craw Wurm", "Craw Wurm", "Craw Wurm", "Craw Wurm", "Craw Wurm", "Craw Wurm"];
        var other = new TestSeat(Deck: library, Life: defender == "life 3" ? 3 : 20);
        using var game = new TestGame(new TestSeat(Deck: library), other, seats > 2 ? other : null, dave: seats > 3 ? other : null);
        foreach (var name in board) game.Place(game.Alice, name);
        foreach (var name in hand) game.Place(game.Alice, name, ZoneType.Hand);
        foreach (var opponent in game.Players.Skip(1))
        {
            if (defender == "poison 9") opponent.AddPoisonCounters(9);
            else if (defender.Length > 0 && defender != "life 3") game.Place(opponent, defender);
            game.SetAgent(opponent, new HeuristicBotAgent());
        }
        game.SetAgent(game.Alice, Bot(game, game.Alice, client));
        var seen = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(casts, seen.Select(cast => $"{cast.Spell.Card!.Name}: {PriceOf(cast)}"));
        if (defender is "life 3" or "poison 9") Assert.Contains(game.Players, player => player.HasLost);
    }

    private static string PriceOf(SpellCastEvent cast) =>
        ((Majik.Core.Spells.Spell)cast.Spell).Program?.Alternative.TurnKeyword?.ToString() ?? "printed";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACommanderAboutToWinAndAnAttackerAboutToFinishAPlaneswalkerStay(bool client)
    {
        // CR 704.5i, 704.6c.
        foreach (var what in new[] { "commander", "planeswalker", "planeswalker with more loyalty" })
        {
            var seat = new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Isamaru, Hound of Konda"]);
            using var game = new TestGame(seat, seat, format: GameFormat.Commander);
            var attacker = (Permanent)game.CommandersOf(game.Alice)[0];
            game.Enter(game.Alice, attacker);
            object defender = game.Bob;
            if (what == "commander") game.Game.Commanders.NoteCombatDamage(attacker, game.Bob, 19);
            else
            {
                var walker = (Permanent)game.Place(game.Bob, "Liliana of the Veil");
                if (what == "planeswalker") walker.Counters.Remove(Majik.Core.Counters.CounterType.Loyalty, 1);
                defender = walker;
            }
            LiveAttack.Declare(game.Alice, defender, attacker);
            LiveAttack.NoBlocks(game.Alice);
            game.SetTurn(game.Alice, StepStateType.DeclareBlockers);
            var card = game.Place(game.Alice, "Raphael's Technique", ZoneType.Hand);
            game.AddMana(game.Alice, "2R");

            var chosen = await Bot(game, game.Alice, client).ChoosePriorityActionAsync(game.Context());

            if (what == "planeswalker with more loyalty") Assert.Same(card, Assert.IsType<PriorityAction.CastSpell>(chosen).Card);
            else Assert.IsNotType<PriorityAction.CastSpell>(chosen);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BotGamesWithThesePricesEnd(int seats)
    {
        string[] thieves = [.. Copies(6, "Island", "Swamp"), .. Copies(3, Prowler, Fortune, Harlequin, "Oroku Saki, Shredder Rising", Technique,
            "Eagle Vision", "Slither Blade", "Escape Detection")];
        string[] raiders = [.. Copies(6, "Mountain", "Swamp"), .. Copies(3, "Goblin Freerunner", "Boulder Salvo", "Shock", "Raphael, the Nightwatcher",
            "Raphael's Technique", Ninja, "Hill Giant", "Goblin Piker")];
        var (first, second) = (new TestSeat(Deck: thieves), new TestSeat(Deck: raiders));
        using var game = new TestGame(first, second, seats > 2 ? first : null, dave: seats > 3 ? second : null);
        foreach (var (player, index) in game.Players.Select((player, index) => (player, index)))
            game.SetAgent(player, Bot(game, player, client: index % 2 == 0));
        var seen = game.Record<SpellCastEvent>();

        var result = await game.PlayFromStartAsync(turns: 120).WaitAsync(HangGuard.Bound);

        Assert.NotNull(result.Winner);
        Assert.Contains(seen, cast => PriceOf(cast) != "printed");
    }

    private static IEnumerable<string> Copies(int count, params string[] names) => names.SelectMany(name => Enumerable.Repeat(name, count));
}
