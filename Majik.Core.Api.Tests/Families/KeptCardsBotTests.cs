using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Both bots with a look at the top cards that keeps some: what they announce, what they keep, when they stop, and
/// when the rest is ordered.</summary>
public sealed class KeptCardsBotTests
{
    [Theory]
    [InlineData(20, 40, 8)]
    [InlineData(5, 40, 2)]
    [InlineData(3, 40, 1)]
    [InlineData(20, 9, 2)]
    [InlineData(1, 40, null)]
    [InlineData(20, 1, null)]
    public async Task ABotAnnouncesAnXItCanLiveWith(int life, int library, int? expected)
    {
        foreach (var client in new[] { false, true })
        {
            using var game = new TestGame(new(Deck: Enumerable.Repeat("Mountain", library + 1).ToArray()), carol: new(), dave: new());
            var you = game.Alice;
            you.SetLifeTotal(life);
            var spell = game.Place(you, "Stargaze", ZoneType.Hand);
            for (var i = 0; i < 9; i++) game.Place(you, "Swamp");
            game.SetAgent(you, Bot(you, client));
            var announced = new List<int?>();
            game.Services.EventBus.Subscribe<StackObjectAddedEvent>(added =>
            {
                if (added.StackObject is Majik.Core.Spells.Spell cast && cast.Card == spell) announced.Add(cast.ChosenX);
            });

            await game.RunTurnAsync(you, 2);

            Assert.Equal(expected is { } x ? [x] : [], announced);
            Assert.False(you.HasLost);
            Assert.Equal(life - (expected ?? 0), you.LifeTotal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotLosesItsLastLifeToNoXOfItsOwn(bool client)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), carol: new(), dave: new());
        var you = game.Alice;
        you.SetLifeTotal(3);
        var spell = game.Place(you, "Terisiare's Devastation", ZoneType.Hand);
        game.Place(game.Bob, "Serra Angel");
        for (var i = 0; i < 9; i++) game.Place(you, "Swamp");
        game.SetAgent(you, Bot(you, client));

        await game.RunTurnAsync(you, 2);

        Assert.False(you.HasLost);
        Assert.True(spell.Zone == ZoneType.Hand || you.LifeTotal is 1 or 2);
    }

    [Theory]
    [InlineData(15, true)]
    [InlineData(14, false)]
    public void ALookEveryTurnStopsWhileCardsAreLeftToDraw(int library, bool uses)
    {
        using var game = new TestGame(new(Deck: Enumerable.Repeat("Mountain", library).ToArray()), carol: new(), dave: new());
        var you = game.Alice;
        var browse = Assert.Single(game.Place(you, "Browse").Abilities.OfType<ActivatedAbility>());
        game.SetTurn(game.Players[^1], StepStateType.End);

        Assert.Equal(uses, LibraryActivationPolicy.WorthActivating(game.Context(you), browse));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotUsesItsLandsForALookBeforeItsTurnAndKeepsAReserve(bool client)
    {
        using var game = new TestGame(new(Deck: Enumerable.Repeat("Swamp", 24).ToArray()),
            new(Deck: Enumerable.Repeat("Swamp", 24).ToArray()));
        var you = game.Alice;
        game.Place(you, "Browse");
        for (var i = 0; i < 4; i++) game.Place(you, "Island");
        game.SetAgent(you, Bot(you, client));

        for (var turn = 2; turn < 14; turn++) await game.RunTurnAsync(turn % 2 == 0 ? you : game.Bob, turn);

        Assert.False(you.HasLost);
        Assert.Equal(8, you.Zones.Exile.Count);
        Assert.Equal(8, you.Zones.Library.Count);
    }

    [Theory]
    [InlineData(6, 20, 2)]
    [InlineData(9, 20, 3)]
    [InlineData(12, 20, 4)]
    [InlineData(12, 11, null)]
    public async Task BothBotsLookAsDeepAsTheyCanWithoutSpendingTheirLibraryReserve(int mana, int library, int? expected)
    {
        foreach (var client in new[] { false, true })
        {
            using var game = new TestGame(new(Deck: Enumerable.Repeat("Mountain", library).ToArray()), carol: new(), dave: new());
            var you = game.Alice;
            var rig = game.Place(you, "The Mana Rig");
            var bot = Bot(you, client);
            game.SetAgent(you, bot);
            game.SetTurn(game.Players[^1], StepStateType.End);
            game.AddMana(you, $"{{{mana}}}");
            var log = new DecisionLog();
            log.Attach(game.Game);

            var action = await bot.ChoosePriorityActionAsync(game.Context(you));
            if (expected is null)
            {
                Assert.IsNotType<PriorityAction.ActivateAbility>(action);
                continue;
            }

            var activation = Assert.IsType<PriorityAction.ActivateAbility>(action);
            Assert.Same(rig, activation.Ability.Source);
            Assert.True(await game.ActAsync(you, activation));
            await game.ResolveAsync();

            var look = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseSome<ICard>>(),
                decision => decision.Context.Reason == DecisionReason.LookedAt);
            Assert.Equal(expected.Value, look.Shown!.Count);
            Assert.Equal(2, you.Zones.Hand.Count);
        }
    }

    [Theory]
    [InlineData(3, ZoneType.Graveyard)]
    [InlineData(4, ZoneType.Hand)]
    public async Task ABotGivesUpASpellItCannotSoonCast(int lands, ZoneType expected)
    {
        using var game = new TestGame(new(Deck: Enumerable.Repeat("Shock", 20).ToArray()), carol: new(), dave: new());
        var you = game.Alice;
        var spell = game.Place(you, "Visionary's Dance", ZoneType.Hand);
        for (var i = 0; i < lands; i++) game.Place(you, "Island");
        game.SetAgent(you, Bot(you, client: true));

        await game.RunTurnAsync(game.Players[^1], 2);

        Assert.Equal(expected, spell.Zone);
    }

    [Theory]
    [InlineData(8, "Baneslayer Angel", "Serra Angel")]
    [InlineData(2, "Forest", "Doom Blade")]
    public async Task ABotKeepsTheBestPairOfDigThroughTime(int lands, string first, string second)
    {
        foreach (var client in new[] { false, true })
        {
            string[] top = ["Opt", "Forest", "Doom Blade", "Serra Angel", "Mountain", "Baneslayer Angel", "Shock"];
            using var game = new TestGame(new(Deck: [.. top, .. ScenarioKit.Library]), carol: new(), dave: new());
            var you = game.Alice;
            string[] basics = ["Swamp", "Plains"];
            for (var i = 0; i < lands; i++) game.Place(you, basics[i % 2]);
            game.SetAgent(you, Bot(you, client));

            var moves = game.Record<CardMovedEvent>();
            await ScenarioKit.Cast(game, you, "Dig Through Time", "{6}{U}{U}");
            await game.ResolveAsync();

            Assert.Equal(new[] { first, second }.Order(), moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand)
                .Select(move => move.ArrivedCard.Name).Order());
        }
    }

    // CR 608.2c. "You may reveal ... and put it into your hand." is carried out before "Put the rest ... in any order."
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheRestIsOrderedAfterTheRevealedCardHasMoved(int seats)
    {
        using var seating = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Deck: ["Forest", "Grizzly Bears", "Island", .. ScenarioKit.Library]));
        var you = game.Alice;
        for (var i = 0; i < 3; i++) game.Place(you, "Forest");
        var bears = you.Zones.Library.CardsView[1];
        var asked = false;
        game.Script(you).QueueLibraryPick(offered => offered.Single());
        game.Script(you).QueueChoice(rest =>
        {
            asked = true;
            Assert.Equal(ZoneType.Hand, bears.Zone);
            return rest.Reverse().ToArray();
        });

        await game.EnterAsync(you, "Nessian Game Warden");
        await game.ResolveAsync();

        Assert.True(asked);
        Assert.Equal(["Island", "Forest"], you.Zones.Library.CardsView.TakeLast(2).Select(card => card.Name));
    }

    private static IPlayerAgent Bot(Player you, bool client) => client
        ? BotSeat.Create(you, "Default", 1, "heuristic") : new HeuristicBotAgent();
}
