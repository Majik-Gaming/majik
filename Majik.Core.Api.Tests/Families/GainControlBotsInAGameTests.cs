using Majik.Core.Abilities;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Game;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed partial class GainControlBotsInAGameTests
{
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TheCrewTakesTheBestAttackerBeforeCombatAndKeepsTheRestOfItsMana(bool client, int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var crew = game.Place(game.Alice, "Captivating Crew");
        var own = Put(game, game.Alice, "Craw Wurm");
        var small = Put(game, game.Bob, "Ornithopter");
        var best = Put(game, game.Players[^1], "Rumbling Baloth");
        small.Tap();
        best.Tap();
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "6RR");
        var bot = SeatBot(game, client);

        await Activate(game, bot, crew);
        Assert.Same(game.Alice, best.Controller);
        Assert.False(best.IsTapped);
        Assert.Same(game.Bob, small.Controller);
        Assert.Same(game.Alice, own.Controller);
        Assert.Equal(4, game.Alice.ManaPool.Total);
        Assert.Contains((await bot.DeclareAttackersAsync(game.Context(game.Alice), [best])).Attackers,
            attack => attack.Attacker == best);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TheBotKeepsIgnusAndTheFiveTreasuresUntilAnOpponentOffersSomethingWorthTaking(bool client, int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var ignus = Put(game, game.Alice, "Smelt-Ward Ignus");
        var kellogg = Put(game, game.Alice, "Kellogg, Dangerous Mind");
        var own = Put(game, game.Alice, "Hill Giant");
        var treasures = TokenFactory.CreatePredefined(PredefinedToken.Treasure, game.Alice, count: 5);
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "2R");
        var bot = SeatBot(game, client);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Equal(ZoneType.Battlefield, ignus.Zone);
        Assert.All(treasures, treasure => Assert.Equal(ZoneType.Battlefield, treasure.Zone));
        Assert.Same(game.Alice, own.Controller);

        var available = Put(game, game.Players[^1], "Hill Giant");
        available.Tap();
        await Activate(game, bot, ignus);
        Assert.Equal(ZoneType.Graveyard, ignus.Zone);
        Assert.Same(game.Alice, available.Controller);
        Assert.Same(game.Alice, own.Controller);
        Assert.All(treasures, treasure => Assert.Equal(ZoneType.Battlefield, treasure.Zone));
        var permanent = Put(game, game.Players[^1], "Colossus of Sardia");

        await Activate(game, bot, kellogg);
        Assert.Same(game.Alice, permanent.Controller);
        Assert.All(treasures, treasure => Assert.NotEqual(ZoneType.Battlefield, treasure.Zone));
    }

    [Theory]
    [InlineData(false, 2, "Aladdin", "Sol Ring", "1RR")]
    [InlineData(true, 2, "Empress Galina", "Isamaru, Hound of Konda", "UU")]
    [InlineData(false, 4, "Empress Galina", "Isamaru, Hound of Konda", "UU")]
    [InlineData(true, 4, "Aladdin", "Sol Ring", "1RR")]
    public async Task AStandingThiefWaitsForAnotherPlayersPermanentAndTapsOnce(bool client, int seats,
        string thiefName, string targetName, string mana)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var thief = Put(game, game.Alice, thiefName);
        thief.ClearSummoningSickness();
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, mana);
        game.AddMana(game.Alice, mana);
        var bot = SeatBot(game, client);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.False(thief.IsTapped);
        var target = Put(game, game.Players[^1], targetName);

        await Activate(game, bot, thief);
        Assert.True(thief.IsTapped);
        Assert.Same(game.Alice, target.Controller);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TheLandfallOfferIsAcceptedForAnOpponentAndDeclinedForYourOwnCreature(bool client, int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var roil = Put(game, game.Alice, "Roil Elemental");
        var own = Put(game, game.Alice, "Craw Wurm");
        game.SetTurn(game.Alice, turn: 2);
        SeatBot(game, client);
        var added = game.Record<ContinuousEffectAddedEvent>();

        await game.EnterAsync(game.Alice, "Island");
        await game.ResolveAsync();
        Assert.DoesNotContain(added, entry => entry.Effect.Layer == Layer.Control);
        Assert.Same(game.Alice, roil.Controller);
        Assert.Same(game.Alice, own.Controller);
        var taken = Put(game, game.Players[^1], "Rumbling Baloth");

        await game.EnterAsync(game.Alice, "Island");
        await game.ResolveAsync();
        Assert.Same(game.Alice, taken.Controller);
        Assert.Contains(added, entry => entry.Effect.Layer == Layer.Control);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task ACreatureThatCannotAttackCanStillPayForAnActivation(bool client, int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var crew = Put(game, game.Alice, "Captivating Crew");
        crew.Tap();
        var seer = Put(game, game.Alice, "Viscera Seer");
        seer.Tap();
        game.Place(game.Alice, "Mountain", ZoneType.Library);
        var wall = Put(game, game.Players[^1], "Wall of Frost");
        wall.Tap();
        CountersService.Add(wall, CounterType.Stun);
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "3R");
        var bot = SeatBot(game, client);

        await Activate(game, bot, crew);
        Assert.Same(game.Alice, wall.Controller);
        await Activate(game, bot, seer);
        Assert.Equal(ZoneType.Graveyard, wall.Zone);
        Assert.Equal(ZoneType.Battlefield, seer.Zone);
    }

    [Theory]
    [InlineData(false, 7)]
    [InlineData(true, 41)]
    [InlineData(true, 73)]
    public async Task BothBotsFinishSeededFourSeatGamesWithControlCards(bool client, int seed)
    {
        TestSeat Deck() => new(Life: 12, Deck:
            ["Mountain", "Mountain", "Mountain", "Mountain", "Mountain", "Mountain", "Mountain", "Mountain",
                "Threaten", "Act of Treason", "Zealous Conscripts", "Enthralling Victor", "Captivating Crew",
                "Lightning Bolt", "Lightning Bolt", "Rumbling Baloth", "Hill Giant", "Hill Giant"]);
        using var game = new TestGame(Deck(), Deck(), Deck(), seed, dave: Deck(), playersGame: true);
        foreach (var player in game.Players)
        {
            for (var i = 0; i < 5; i++) game.Place(player, "Mountain");
            game.Place(player, "Hill Giant");
            game.Place(player, "Act of Treason", ZoneType.Hand);
            game.Place(player, "Zealous Conscripts", ZoneType.Hand);
            game.Place(player, "Captivating Crew");
            game.SetAgent(player, Bot(player, client, seed));
        }
        var casts = game.Record<SpellCastEvent>();
        using var diagnostics = EngineDiagnostics.Collect();

        var result = await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 100).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.True(result.Standing.Rows.Count(row => row.Left is null) <= 1,
            $"Game reached the turn limit at {result.TurnsPlayed} turns.");
        Assert.Contains(casts, cast => cast.Spell.Card.Name is "Act of Treason" or "Zealous Conscripts");
        Assert.Empty(diagnostics.Faults);
    }

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static async Task Activate(TestGame game, IPlayerAgent bot, ICard source)
    {
        var context = game.Context(game.Alice);
        var decision = await bot.ChoosePriorityActionAsync(context);
        if (decision is not PriorityAction.ActivateAbility)
        {
            var ability = source.Abilities.OfType<ActivatedAbility>().Single();
            var worth = BorrowedCreaturePolicy.ActivationGain(ability, context);
            var blocked = CoreBotPolicies.ActivationCheckList.Engine.Where(check => !check.Allows(context, game.Alice, ability))
                .Select(check => check.GetType().Name);
            Assert.Fail($"Expected {source.Name} activation: {decision}, worth {worth}, blocked by {string.Join(", ", blocked)}.");
        }
        var action = Assert.IsType<PriorityAction.ActivateAbility>(decision);
        Assert.Same(source, action.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, AgentRegistry.Get, game.Context());
    }

    private static IPlayerAgent SeatBot(TestGame game, bool client)
    {
        var bot = Bot(game.Alice, client, seed: 31);
        game.SetAgent(game.Alice, bot);
        return bot;
    }

    private static IPlayerAgent Bot(Player player, bool client, int seed) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, Strategy: "heuristic"))
        : new HeuristicBotAgent();
}
