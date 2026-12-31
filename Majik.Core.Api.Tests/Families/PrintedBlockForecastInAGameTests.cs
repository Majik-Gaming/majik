using FluentAssertions;
using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class PrintedBlockForecastInAGameTests
{
    public static TheoryData<int, bool, string, int, int, string?, bool> Boards()
    {
        var boards = new TheoryData<int, bool, string, int, int, string?, bool>();
        foreach (var seats in new[] { 2, 4 })
        foreach (var shipped in new[] { false, true })
        {
            boards.Add(seats, shipped, "Goblin Elite Infantry", 1, 2, null, false);
            boards.Add(seats, shipped, "Raging Gorilla", 1, 5, null, false);
            boards.Add(seats, shipped, "Giant Badger", 3, 3, null, true);
            boards.Add(seats, shipped, "Guardian of the Gateless", 3, 3, null, true);
            boards.Add(seats, shipped, "Flailing Drake", 2, 3, "Flying", false);
        }
        return boards;
    }

    [Theory]
    [MemberData(nameof(Boards))]
    public async Task TheBotCastsItsBlockerAndUsesItsPrintedNumbers(int seats, bool shipped, string name,
        int enemyPower, int enemyToughness, string? enemyKeyword, bool blocks)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var attacker = new WatchedCreatureFixtures.Creature(enemyPower, enemyToughness, Keyword: enemyKeyword).Place(game, foe);
        var bot = Bot(you, shipped);
        var blocker = await Cast(game, you, bot, name);
        await Declare(game, foe, (attacker, you));

        var plan = await bot.DeclareBlockersAsync(game.Context(you), [attacker], [blocker]);

        if (blocks) Assert.Equal(new BlockerDeclaration(blocker, attacker), Assert.Single(plan.Blockers));
        else Assert.Empty(plan.Blockers);
        if (name == "Flailing Drake")
        {
            var duel = BlockKeywordForecast.ForPair(attacker, blocker);
            Assert.Equal(new BlockKeywordForecast.Size(1, 1), duel.Attacker);
            Assert.Equal(default, duel.Blocker);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task OnlyABigEnoughBlockerStopsSnortingGahr(int seats, bool shipped)
    {
        foreach (var size in new[] { 4, 6 })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var foe = game.Players[^1];
            var blocker = game.Place(you, new Creature("Fixture blocker", "{6}", size, size));
            var bot = Bot(you, shipped);
            var attacker = await Cast(game, foe, Bot(foe, shipped), "Snorting Gahr");
            await Declare(game, foe, (attacker, you));

            var plan = await bot.DeclareBlockersAsync(game.Context(you), [attacker], [blocker]);

            if (size == 6) Assert.Equal(new BlockerDeclaration(blocker, attacker), Assert.Single(plan.Blockers));
            else Assert.Empty(plan.Blockers);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ThreeSmallCreaturesCannotKillGangOfElk(int seats, bool shipped)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var blockers = Enumerable.Range(0, 3).Select(i => game.Place(you, new Creature($"Fixture blocker {i}", "{1}", 2, 3))).ToArray();
        var bot = Bot(you, shipped);
        var attacker = await Cast(game, foe, Bot(foe, shipped), "Gang of Elk");
        await Declare(game, foe, (attacker, you));

        var plan = await bot.DeclareBlockersAsync(game.Context(you), [attacker], blockers);

        Assert.Empty(plan.Blockers);
        Assert.False(BlockKeywordForecast.GangKills(attacker, blockers));
        var changes = BlockKeywordForecast.ForPlan(blockers.Select(blocker => new BlockerDeclaration(blocker, attacker)).ToArray());
        Assert.NotNull(changes);
        Assert.Equal(new BlockKeywordForecast.Size(6, 6), changes[attacker]);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task MurlodontChangesTheTradeOnlyForAnotherBeast(int seats, bool shipped)
    {
        foreach (var kind in new[] { CardSubtype.Beast, CardSubtype.Bear })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var foe = game.Players[^1];
            var blocker = new WatchedCreatureFixtures.Creature(3, 4).Place(game, you);
            var attacker = new WatchedCreatureFixtures.Creature(3, 3, Type: kind).Place(game, foe);
            var watch = await Cast(game, foe, Bot(foe, shipped), "Berserk Murlodont");
            await Declare(game, foe, (attacker, you));

            var plan = await Bot(you, shipped).DeclareBlockersAsync(game.Context(you), [attacker], [blocker]);
            if (kind == CardSubtype.Beast) Assert.Empty(plan.Blockers);
            else Assert.Equal(new BlockerDeclaration(blocker, attacker), Assert.Single(plan.Blockers));

            var changes = BlockKeywordForecast.ForPlan([new(blocker, attacker)]);
            Assert.Equal(kind == CardSubtype.Beast ? new BlockKeywordForecast.Size(1, 1) : default,
                changes?.GetValueOrDefault(attacker) ?? default);
            Assert.Equal(default, changes?.GetValueOrDefault(watch) ?? default);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheBotAttacksIntoAFourFourWithItsSlashingTiger(int seats, bool shipped)
    {
        foreach (var tiger in new[] { false, true })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var foe = game.Players[^1];
            foreach (var enemy in game.Players.Where(player => player != you))
                game.Place(enemy, new Creature("Fixture blocker", "{4}", 4, 4));
            var bot = Bot(you, shipped);
            var attacker = tiger ? await Cast(game, you, bot, "Slashing Tiger")
                : (Permanent)game.Place(you, new Creature("Fixture ordinary attacker", "{2}{G}{G}", 3, 3));
            game.SetTurn(you, StepStateType.DeclareAttackers);
            var request = new AttackRequest(you, [attacker], game.Players, game.Services.Effects, game.Services.AttackRestrictions);

            var plan = await bot.DeclareAttackersAsync(game.Context(you).Declaring(request), request.Eligible);

            if (tiger) Assert.Same(attacker, Assert.Single(plan.Attackers).Attacker);
            else Assert.Empty(plan.Attackers);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AGahrWithoutItsAbilitiesIsAOneOneThatDoesNotGrow(int seats, bool shipped)
    {
        using var game = Seats(seats);
        var foe = game.Players[^1];
        var gahr = (Permanent)game.Place(foe, "Snorting Gahr");
        ((Permanent)game.Place(game.Alice, "Frogify")).AttachAura(gahr);
        var bear = Bear(game, game.Alice);
        await Declare(game, foe, (gahr, game.Alice));

        var plan = await Bot(game.Alice, shipped).DeclareBlockersAsync(game.Context(game.Alice), [gahr], [bear]);

        Assert.Equal(new BlockerDeclaration(bear, gahr), Assert.Single(plan.Blockers));
        Assert.Equal(default, BlockKeywordForecast.ForPair(gahr, bear).Attacker);
    }

    /// <summary>The damage of a third player's permanent counts like that of one's own.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AThirdPlayersMinefieldKeepsASmallBlockerHome(bool shipped)
    {
        using var game = Seats(4);
        game.Place(game.Carol, "Powerstone Minefield");
        var attacker = new WatchedCreatureFixtures.Creature(1, 3).Place(game, game.Bob);
        var bear = Bear(game, game.Alice);
        await Declare(game, game.Bob, (attacker, game.Alice));

        var plan = await Bot(game.Alice, shipped).DeclareBlockersAsync(game.Context(game.Alice), [attacker], [bear]);

        Assert.Empty(plan.Blockers);
    }

    /// <summary>One watcher answers for each attacker of a plan by itself, whichever of them the plan names first.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MurlodontChangesOnlyTheBeastOfTwoBlockedAttackers(bool beastFirst)
    {
        using var game = Seats(2);
        var bear = new WatchedCreatureFixtures.Creature(3, 3, Type: CardSubtype.Bear).Place(game, game.Bob);
        var beast = new WatchedCreatureFixtures.Creature(3, 3, Type: CardSubtype.Beast).Place(game, game.Bob);
        game.Place(game.Bob, "Berserk Murlodont");
        await Declare(game, game.Bob, (bear, game.Alice), (beast, game.Alice));
        BlockerDeclaration[] plan = [new(Bear(game, game.Alice), bear), new(Bear(game, game.Alice), beast)];

        var changes = BlockKeywordForecast.ForPlan(beastFirst ? [.. plan.Reverse()] : plan);

        Assert.NotNull(changes);
        Assert.Equal(new BlockKeywordForecast.Size(1, 1), Assert.Single(changes, entry => entry.Value != default).Value);
        Assert.Equal(new BlockKeywordForecast.Size(1, 1), changes[beast]);
    }

    [Fact]
    public async Task GuardianCountsBothAttackersInTheSameDeclaration()
    {
        using var game = Seats(2);
        var guardian = (Permanent)game.Place(game.Alice, "Guardian of the Gateless");
        var first = Bear(game, game.Bob);
        var second = Bear(game, game.Bob);
        await Declare(game, game.Bob, (first, game.Alice), (second, game.Alice));
        BlockerDeclaration[] plan = [new(guardian, first), new(guardian, second)];
        Assert.True(BlockKeywordForecast.SurvivesSharedBlock(guardian, second, [new(guardian, first)]));
        var forecast = BlockKeywordForecast.ForPlan(plan);
        Assert.NotNull(forecast);
        Assert.Equal(new BlockKeywordForecast.Size(2, 2), forecast[guardian]);

        game.Game.Combat!.DeclareBlockers(plan);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Bob);
        await game.ResolveAsync();

        Assert.Equal((5, 5), (guardian.GetEffectivePower(), guardian.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task JohtullWurmShrinksForEachBlockerAfterTheFirst(int count)
    {
        using var game = Seats(2);
        var wurm = (Permanent)game.Place(game.Alice, "Johtull Wurm");
        var blockers = Enumerable.Range(0, count).Select(_ => Bear(game, game.Bob)).ToArray();
        await Declare(game, game.Alice, (wurm, game.Bob));
        var plan = blockers.Select(blocker => new BlockerDeclaration(blocker, wurm)).ToArray();
        var extra = count - 1;
        Assert.Equal(default, BlockKeywordForecast.ForPair(wurm, blockers[0]).Attacker);
        var forecast = BlockKeywordForecast.ForPlan(plan);
        Assert.Equal(new BlockKeywordForecast.Size(-2 * extra, -extra), forecast?.GetValueOrDefault(wurm) ?? default);
        var power = wurm.GetEffectivePower();
        var toughness = wurm.GetEffectiveToughness();

        game.Game.Combat!.DeclareBlockers(plan);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        await game.ResolveAsync();

        Assert.Equal((power - 2 * extra, toughness - extra), (wurm.GetEffectivePower(), wurm.GetEffectiveToughness()));
    }

    [Fact]
    public void ThePrintedForecastDoesNotAllocateWithNoListeningCards()
    {
        using var game = Seats(2);
        var attacker = Bear(game, game.Alice);
        var blocker = Bear(game, game.Bob);
        var blocks = new BlockerDeclaration[] { new(blocker, attacker) };
        Assert.False(BlockKeywordForecast.HasPrintedChanges(attacker));
        var duel = BlockKeywordForecast.ForPair(attacker, blocker);
        Assert.Equal(default, duel.Attacker);
        Assert.Equal(default, duel.Blocker);
        Assert.Null(BlockKeywordForecast.ForPlan(blocks));
        AllocationMeasurement.MeasureBytes(() =>
        {
            BlockKeywordForecast.ForPair(attacker, blocker);
            BlockKeywordForecast.ForPlan(blocks);
        }).RequireClean().Should().Be(0);
    }

    private static IPlayerAgent Bot(Player player, bool shipped)
    {
        IPlayerAgent bot = shipped ? BotSeat.Create(player, "Midrange", seed: 7563, strategy: "heuristic") : new HeuristicBotAgent();
        return bot;
    }

    private static async Task<Permanent> Cast(TestGame game, Player you, IPlayerAgent bot, string name)
    {
        var card = (Permanent)game.Place(you, name, ZoneType.Hand);
        game.SetTurn(you, StepStateType.PreCombatMain);
        var basics = new[] { ("G", "Forest"), ("R", "Mountain"), ("W", "Plains") };
        foreach (var (symbol, land) in basics)
            if (card.ManaCost!.Contains(symbol, StringComparison.Ordinal))
                for (var i = 0; i < Majik.Core.ValueObjects.ManaCost.Parse(card.ManaCost!).TotalValue; i++) game.Place(you, land);
        game.SetAgent(you, bot);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(card, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        game.SetAgent(you, game.Script(you));
        await game.RunTurnAsync(you, turn: 2);
        return card;
    }
}
