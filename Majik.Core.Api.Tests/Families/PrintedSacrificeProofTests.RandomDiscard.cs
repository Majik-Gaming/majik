using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PrintedSacrificeProofTests
{
    [GeneratedRegex(@"^ deals (?<amount>\d+) damage to any target\.$")]
    private static partial Regex DealsToAnyTarget();

    private static Match? RandomDiscardDamage(string name, CardEntity row) =>
        PrintedLines.Of(row) is [_, { Text: "As an additional cost to cast this spell, discard a card at random." }, var damage]
        && damage.Text.StartsWith(name, StringComparison.Ordinal) ? DealsToAnyTarget().Match(damage.Text[name.Length..]) : null;

    // CR 601.2h, 701.9b, 702.35a. The game chooses from the other cards in hand. The discard is paid on
    // casting and stays paid after a counter. Madness still gets its exile and its own trigger.
    private static async Task PayRandomDiscardForDamage(CardEntity row, Match damage)
    {
        var amount = int.Parse(damage.Groups["amount"].Value, CultureInfo.InvariantCulture);
        var outcomes = new HashSet<string>(StringComparer.Ordinal);
        for (var seed = 1; seed <= 8; seed++)
            outcomes.Add(await Cast(seed, countered: seed % 2 == 0, madness: false));
        Assert.True(outcomes.Count > 1);
        await Cast(1, countered: true, madness: true);
        foreach (var client in new[] { false, true }) await BotPaysForLethalDamage(row, amount, client);

        async Task<string> Cast(int seed, bool countered, bool madness)
        {
            using var game = new TestGame(seed: seed);
            NodePilot.Table.Count();
            var caster = game.Alice;
            var target = game.Players[^1];
            var spell = game.Place(caster, row.Name, ZoneType.Hand);
            game.AddMana(caster, row.ManaCost!);
            string[] hand = madness ? ["Fiery Temper"] : ["Forest", "Island", "Mountain", "Swamp"];
            var payment = hand.Select(name => game.Place(caster, name, ZoneType.Hand)).ToArray();
            var discarded = game.Record<DiscardedEvent>();
            var decisions = new DecisionLog();
            decisions.Attach(game.Game);

            Assert.True(await game.CastAsync(caster, spell, target));
            var cost = Assert.Single(discarded);
            Assert.True(cost.WasCost);
            Assert.Same(caster, cost.Player);
            Assert.Contains(cost.Card, payment);
            Assert.DoesNotContain(decisions.Entries, entry => entry.Decision is DeclarativeChoice);
            Assert.Equal(madness ? ZoneType.Exile : ZoneType.Graveyard, cost.Card.Zone);
            Assert.Equal(20, target.LifeTotal);
            if (countered)
            {
                var cast = game.Services.Stack.GetAll().OfType<StackSpell>().Single();
                await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", cast);
            }
            await game.ResolveAsync();
            Assert.Equal(countered ? 20 : 20 - amount, target.LifeTotal);
            Assert.Equal(ZoneType.Graveyard, cost.Card.Zone);
            Assert.DoesNotContain(cost.Card, caster.Zones.Hand.GetCards());
            if (madness) Assert.NotNull(Assert.IsAssignableFrom<Card>(cost.Card).ReachedByMadnessFrom);
            return cost.Card.Name;
        }
    }

    private static async Task BotPaysForLethalDamage(CardEntity row, int amount, bool client, bool finishGame = false)
    {
        const int seed = 901;
        var seat = new TestSeat(Deck: ["Mountain", "Mountain", "Mountain"]);
        using var game = new TestGame(seat, seat, seat, seed: seed, dave: seat, playersGame: finishGame);
        var caster = game.Alice;
        var foe = game.Bob;
        foe.LifeTotal = amount;
        game.Place(foe, "Scaled Wurm");
        var fodder = game.Place(caster, "Forest", ZoneType.Hand);
        var spell = game.Place(caster, row.Name, ZoneType.Hand);
        game.SetTurn(foe, StepStateType.End);
        game.AddMana(caster, row.ManaCost!);
        IPlayerAgent Agent(int i) => (i % 2 == 0) == client
            ? new BotPlayerAgent(game.Players[i], new BotConfig("Default", Strategy: "heuristic", RandomSeed: seed + i))
            : new HeuristicBotAgent();

        var bot = Agent(0);
        game.SetAgent(caster, bot);
        if (finishGame)
            for (var i = 1; i < game.Players.Count; i++) game.SetAgent(game.Players[i], Agent(i));

        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(caster)));
        Assert.Same(spell, action.Card);
        Assert.True(await game.ActAsync(caster, action));
        var cast = Assert.IsType<StackSpell>(game.Services.Stack.Top);
        Assert.Same(foe, Assert.Single(cast.ChosenTargets));
        Assert.Equal(ZoneType.Graveyard, fodder.Zone);
        await game.ResolveAsync();

        Assert.True(foe.HasLost);
        Assert.All(game.Players.Where(player => player != foe), player => Assert.Equal(20, player.LifeTotal));
        if (finishGame)
        {
            var played = await game.PlayOnAsync(game.Carol, turn: 2, lastTurn: 24).WaitAsync(HangGuard.Bound);
            Assert.NotNull(played.Winner);
            Assert.Equal(4, played.Standing.Rows.Count);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FourBotsFinishGamesWithRandomDiscardDamage(bool client)
    {
        var cards = (from name in ReleasedCardsAtFourSeatsInAGameTests.Names
                     let row = EmbeddedCardRepository.Shared.GetByName(name)!
                     let damage = RandomDiscardDamage(name, row)
                     where damage is { Success: true }
                     select (Row: row, Amount: int.Parse(damage!.Groups["amount"].Value, CultureInfo.InvariantCulture))).ToArray();
        Assert.NotEmpty(cards);
        foreach (var (row, amount) in cards)
            await BotPaysForLethalDamage(row, amount, client, finishGame: true);
    }
}
