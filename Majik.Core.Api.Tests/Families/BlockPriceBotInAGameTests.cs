using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// What both bots, at two and at four seats, make of the price of a block or an attack: life lost to a permanent that
/// watches it, and damage or a smaller size for the creature itself. Each board is played beside the same board where
/// the price is not there, or is worth paying.
/// </summary>
[OwnCardRows("what both bots choose when a permanent sets a price on a block or an attack")]
public sealed class BlockPriceBotInAGameTests
{
    private const string Watched = "Heat of Battle;Carnage Gladiator";

    /// <summary>Life of the deciding player, their creatures, the attackers, the watching permanents (on the first
    /// creature when they attach), and the attacker of each block the bot makes.</summary>
    public static TheoryData<int, bool, int, string, string, string, string> Blocks()
    {
        var boards = new TheoryData<int, bool, int, string, string, string, string>();
        foreach (var seats in new[] { 2, 4 })
        foreach (var shipped in new[] { false, true })
        {
            void Board(int life, string mine, string theirs, string watchers, string blocked) =>
                boards.Add(seats, shipped, life, mine, theirs, watchers, blocked);

            // A size that stands beside a keyword.
            Board(20, "3/3", "1/1", "", "0");
            Board(20, "3/3", "Dwarven Berserker", "", "");
            Board(20, "5/5", "Dwarven Berserker", "", "0");
            // A creature that dies is worth a little life, and nothing is worth the last of it.
            Board(20, "3/4", "1/1", "Battle Strain", "0");
            Board(20, "3/4", "0/1", "Battle Strain", "");
            Board(20, "3/4", "2/2", "Contaminated Bond", "0");
            Board(20, "5/6", "4/4", "Contaminated Bond;Sinister Possession", "0");
            Board(20, "5/6", "Vicious Battlerager", "", "0");
            Board(4, "5/6", "Vicious Battlerager", "", "");
            // Each block costs 2: three of them would lose the game that one of them saves.
            Board(5, "3/6;3/6;3/6", "1/1;1/1;4/4", Watched, "2");
            Board(3, "3/4;3/4", "2/2;1/1", "Heat of Battle", "0,1");
            // Damage to the blocking creature itself.
            Board(20, "2/2", "1/3", "", "0");
            Board(20, "2/2", "1/3", "Powerstone Minefield", "");
            Board(20, "2/3", "1/3", "Powerstone Minefield", "");
            Board(20, "2/4", "1/3", "Powerstone Minefield", "0");
            Board(20, "Silver Knight", "1/3", "Powerstone Minefield", "0");
            Board(20, "2/2 Indestructible", "1/6", "Powerstone Minefield", "0");
        }
        return boards;
    }

    [Theory]
    [MemberData(nameof(Blocks))]
    public async Task TheBotPaysForABlockOnlyWhatItIsWorth(int seats, bool shipped, int life, string mine, string theirs,
        string watchers, string blocked)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var blockers = Put(game, you, mine);
        var attackers = Put(game, foe, theirs);
        Watch(game, you, watchers, blockers[0]);
        you.LifeTotal = life;
        await Declare(game, foe, [.. attackers.Select(attacker => (attacker, (object)you))]);

        var plan = await Bot(you, shipped).DeclareBlockersAsync(game.Context(you), attackers, blockers);

        Assert.Equal(blocked, string.Join(",", plan.Blockers.Select(pair => attackers.IndexOf(pair.Attacker)).Order()));
        game.Game.Combat!.DeclareBlockers(plan.Blockers);
        await DefendingPlayerDamageInAGameTests.Announce(game, foe);
        await game.ResolveAsync();
        Assert.True(you.LifeTotal > 0);
    }

    /// <summary>Two creatures hold an attacker with menace together, so one of them alone is no plan.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheEngineBotNeverHalvesAPairThatHoldsAnAttacker(int seats)
    {
        foreach (var life in new[] { 20, 4 })
        {
            using var game = Seats(seats);
            var blockers = Put(game, game.Alice, "3/3;3/3");
            var attackers = Put(game, game.Players[^1], "5/4 Menace");
            Watch(game, game.Alice, "Battle Strain", blockers[0]);
            game.Alice.LifeTotal = life;
            await Declare(game, game.Players[^1], (attackers[0], game.Alice));

            var plan = await Bot(game.Alice, shipped: false).DeclareBlockersAsync(game.Context(game.Alice), attackers, blockers);

            Assert.Equal(2, plan.Blockers.Count);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AtTwoLifeTheEngineBotHoldsALethalAttackerWithOneCreature(int seats)
    {
        using var game = Seats(seats);
        var blockers = Put(game, game.Alice, "2/2;2/2");
        var attackers = Put(game, game.Players[^1], "3/4");
        Watch(game, game.Alice, "Battle Strain", blockers[0]);
        game.Alice.LifeTotal = 2;
        await Declare(game, game.Players[^1], (attackers[0], game.Alice));

        var plan = await Bot(game.Alice, shipped: false).DeclareBlockersAsync(game.Context(game.Alice), attackers, blockers);

        Assert.Single(plan.Blockers);
    }

    public static TheoryData<int, bool, int, string, string, string, bool> Attacks()
    {
        var boards = new TheoryData<int, bool, int, string, string, string, bool>();
        foreach (var seats in new[] { 2, 4 })
        foreach (var shipped in new[] { false, true })
        {
            boards.Add(seats, shipped, 20, "1/1", "", "", true);
            boards.Add(seats, shipped, 20, "1/1", "", "Contaminated Bond", false);
            boards.Add(seats, shipped, 20, "3/3", "", "Contaminated Bond", true);
            boards.Add(seats, shipped, 3, "3/3", "", "Contaminated Bond", false);
            boards.Add(seats, shipped, 20, "1/1", "", "Luminous Wake", true);
            boards.Add(seats, shipped, 20, "3/3", "1/1", "Powerstone Minefield", true);
            boards.Add(seats, shipped, 20, "2/2", "1/1", "Powerstone Minefield", false);
        }
        return boards;
    }

    [Theory]
    [MemberData(nameof(Attacks))]
    public async Task TheBotAttacksOnlyWhenTheAttackIsWorthItsPrice(int seats, bool shipped, int life, string mine,
        string theirs, string watchers, bool attacks)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var creatures = Put(game, you, mine);
        foreach (var foe in game.Players.Where(player => player != you)) Put(game, foe, theirs);
        Watch(game, you, watchers, creatures[0]);
        you.LifeTotal = life;
        game.SetTurn(you, StepStateType.DeclareAttackers);
        var request = new AttackRequest(you, creatures, game.Players, game.Services.Effects, game.Services.AttackRestrictions);

        var plan = await Bot(you, shipped).DeclareAttackersAsync(game.Context(you).Declaring(request), request.Eligible);

        Assert.Equal(attacks ? 1 : 0, plan.Attackers.Count);
    }

    /// <summary>The Aura that hurts goes on their creature, the one that helps on the bot's own.</summary>
    [Theory]
    [InlineData("Contaminated Bond", "Swamp", false)]
    [InlineData("Sinister Possession", "Swamp", false)]
    [InlineData("Favor of the Woods", "Forest", true)]
    [InlineData("Luminous Wake", "Plains", true)]
    public async Task TheBotPutsEachAuraOnTheRightSide(string name, string land, bool onItsOwn)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var shipped in new[] { false, true })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var aura = (Permanent)game.Place(you, name, ZoneType.Hand);
            foreach (var player in game.Players) Put(game, player, "3/3;2/2");
            for (var i = 0; i < ManaCost.Parse(aura.ManaCost!).TotalValue; i++) game.Place(you, land);
            game.SetTurn(you, StepStateType.PreCombatMain);
            var bot = Bot(you, shipped);
            game.SetAgent(you, bot);

            var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
            Assert.True(await game.ActAsync(you, cast));
            await game.ResolveAsync();

            Assert.Equal(onItsOwn, aura.Enchanted is Permanent { } host && host.Controller == you);
            Assert.NotNull(aura.Enchanted);
        }
    }

    private static IPlayerAgent Bot(Player player, bool shipped) =>
        shipped ? BotSeat.Create(player, "Midrange", seed: 7560) : new HeuristicBotAgent();

    private static List<Permanent> Put(TestGame game, Player player, string creatures) =>
        [.. Names(creatures).Select(text =>
        {
            if (!char.IsDigit(text[0])) return (Permanent)game.Place(player, text);
            var parts = text.Split([' ', '/'], 3);
            return new WatchedCreatureFixtures.Creature(int.Parse(parts[0]), int.Parse(parts[1]),
                Mana: $"{{{Math.Max(1, int.Parse(parts[0]))}}}", Keyword: parts.ElementAtOrDefault(2)).Place(game, player);
        })];

    private static void Watch(TestGame game, Player player, string watchers, Permanent host)
    {
        foreach (var name in Names(watchers))
        {
            var watcher = (Permanent)game.Place(player, name);
            if (watcher.HasSubtype(CardSubtype.Aura)) watcher.AttachAura(host);
        }
    }

    private static string[] Names(string list) => list.Split(';', StringSplitOptions.RemoveEmptyEntries);
}
