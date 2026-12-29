using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Bot.Tests;

public sealed class ReleasedCombatAndConvokeInBotGamesTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsCastTheNewCardsAtFourSeats(bool clientBot)
    {
        const int seed = 47;
        string[] newCards = ["Meeting of Minds", "Sundering Vitae", "Zhur-Taa Goblin"];
        var shuffle = new Random(seed);
        TestSeat Seat()
        {
            string[] bodies = ["Grizzly Bears", "Goblin Piker", "Ornithopter", "Steel Overseer"];
            var deck = Enumerable.Repeat("Forest", 12).Concat(Enumerable.Repeat("Island", 10))
                .Concat(Enumerable.Repeat("Mountain", 10))
                .Concat(bodies.Concat(newCards).SelectMany(name => Enumerable.Repeat(name, 4))).ToArray();
            shuffle.Shuffle(deck);
            return new TestSeat(Deck: deck);
        }

        using var game = new TestGame(Seat(), Seat(), Seat(), seed, GameFormat.Vintage, dave: Seat(), playersGame: true);
        foreach (var player in game.Players)
            game.SetAgent(player, Bot(player, clientBot, seed));

        var cast = new HashSet<string>(StringComparer.Ordinal);
        var wrongTargets = new List<string>();
        var riot = new List<(int Counters, bool Haste)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Battlefield && e.ArrivedCard is Permanent { Name: "Zhur-Taa Goblin" } goblin)
                riot.Add((goblin.Counters.Count(CounterType.PlusOnePlusOne), CombatAbilities.HasHaste(goblin)));
        });
        game.Services.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (!newCards.Contains(e.Spell.Card.Name)) return;
            cast.Add(e.Spell.Card.Name);
            if (e.Spell.Card.Name == "Sundering Vitae" && e.Spell is Spell { ChosenTargets: [Permanent target] }
                && target.Controller == e.Spell.Controller)
                wrongTargets.Add(target.Name);
        });

        var result = await game.PlayFromStartAsync(turns: 160).WaitAsync(HangGuard.Bound);

        Assert.NotNull(result.Winner);
        Assert.Equal(newCards, cast.Order(StringComparer.Ordinal));
        Assert.NotEmpty(riot);
        Assert.All(riot, choice => Assert.True(choice is (1, false) or (0, true)));
        Assert.Empty(wrongTargets);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotsRiotCreatureHasHasteWhenItCannotReceiveACounter(bool clientBot)
    {
        using var game = new TestGame(carol: new(), dave: new(), playersGame: true);
        var you = game.Alice;
        var goblin = (Permanent)game.Place(you, "Zhur-Taa Goblin", ZoneType.Hand);
        game.Place(game.Bob, "Solemnity");
        game.SetAgent(you, Bot(you, clientBot, seed: 47));
        game.AddMana(you, "RG");

        Assert.True(await game.CastAsync(you, goblin));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, goblin.Zone);
        Assert.Equal(0, goblin.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(CombatAbilities.HasHaste(goblin));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithManaAvailableTheBotKeepsItsBlockerAndItsSacrificeManaCreature(bool clientBot)
    {
        using var game = new TestGame(carol: new(), dave: new(), playersGame: true);
        var you = game.Alice;
        var blocker = (Permanent)game.Place(you, "Wall of Stone");
        blocker.ClearSummoningSickness();
        var barbarian = game.Place(you, "Reckless Barbarian");
        game.Place(game.Bob, "Craw Wurm");
        var spell = game.Place(you, "Meeting of Minds", ZoneType.Hand);
        game.SetAgent(you, Bot(you, clientBot, seed: 47));
        game.SetTurn(game.Bob);
        game.AddMana(you, "3U");

        Assert.True(await game.CastAsync(you, spell));
        Assert.False(blocker.IsTapped);
        Assert.Equal(ZoneType.Battlefield, barbarian.Zone);
        Assert.True(you.ManaPool.IsEmpty);
    }

    private static IPlayerAgent Bot(Player player, bool clientBot, int seed) =>
        clientBot ? new BotPlayerAgent(player, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: seed))
            : new HeuristicBotAgent();
}
