using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PlayersDiscardInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsWaitForAnOpponentWithCardsAndAimAtThatSeat(bool client)
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var caster = game.Alice;
        var spell = game.Place(caster, "Mind Rot", ZoneType.Hand);
        var bot = Bot(caster, client, seed: 31);
        game.SetAgent(caster, bot);
        game.SetTurn(caster, StepStateType.PreCombatMain);
        for (var i = 0; i < 3; i++) game.Place(caster, "Swamp");
        game.AddMana(caster, "2B");

        Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(caster)));

        var victim = game.Players[3];
        game.Place(victim, "Forest", ZoneType.Hand);
        game.Place(victim, "Mountain", ZoneType.Hand);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(caster)));
        Assert.Same(spell, cast.Card);
        Assert.True(await game.ActAsync(caster, cast));
        var discarded = game.Record<DiscardedEvent>();
        await game.ResolveAsync();

        Assert.Equal(2, discarded.Count);
        Assert.All(discarded, item => Assert.Same(victim, item.Player));
    }

    [Theory]
    [InlineData("Hymn to Tourach", 17)]
    [InlineData("Delirium Skeins", 32)]
    public async Task NewDiscardSpellsResolveInASeededFourBotGame(string name, int seed)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Swamp", 24).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        var caster = game.Alice;
        var spell = game.Place(caster, name, ZoneType.Hand);
        var casterBot = Bot(caster, client: true, seed);
        foreach (var seat in game.Players)
            game.SetAgent(seat, seat == caster ? casterBot : Bot(seat, client: false, seed));
        for (var i = 0; i < 4; i++) game.Place(caster, "Swamp");
        foreach (var seat in game.Players.Skip(1))
            for (var i = 0; i < 5; i++) game.Place(seat, "Swamp", ZoneType.Hand);
        game.SetTurn(caster, StepStateType.PreCombatMain);
        game.AddMana(caster, "BBB");
        var cast = Assert.IsType<PriorityAction.CastSpell>(await casterBot.ChoosePriorityActionAsync(game.Context(caster)));
        Assert.Same(spell, cast.Card);
        var discarded = game.Record<DiscardedEvent>();
        Assert.True(await game.ActAsync(caster, cast));
        await game.PlayOnAsync(caster, turn: 1, lastTurn: 5).WaitAsync(HangGuard.Bound);

        Assert.NotEmpty(discarded);
        var batch = discarded[0].Together.Discards;
        if (name == "Hymn to Tourach")
        {
            Assert.Equal(2, batch.Count);
            Assert.NotSame(caster, Assert.Single(batch.Select(item => item.Player).Distinct()));
        }
        else
            Assert.All(game.Players, seat => Assert.Equal(seat == caster ? 0 : 3, batch.Count(item => item.Player == seat)));
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    // CR 601.2b: X is announced before the target. More than the fullest hand buys nothing, and at 0 the card is wasted.
    [Theory]
    [InlineData("Mind Twist", 8, 1, 1)]
    [InlineData("Mind Twist", 8, 4, 4)]
    [InlineData("Mind Twist", 4, 7, 3)]
    [InlineData("Mind Twist", 1, 4, 0)]
    [InlineData("Mind Shatter", 8, 2, 2)]
    [InlineData("Mind Shatter", 2, 3, 0)]
    public async Task BothBotsSizeXToTheFullestHand(string name, int swamps, int cards, int expected)
    {
        foreach (var client in new[] { false, true })
        {
            using var table = TestGame.AtLeastSeats(4);
            using var game = new TestGame();
            var caster = game.Players[1];
            game.Place(caster, name, ZoneType.Hand);
            for (var i = 0; i < swamps; i++) game.Place(caster, "Swamp");
            for (var i = 0; i < cards; i++) game.Place(game.Players[3], "Forest", ZoneType.Hand);
            game.Place(game.Players[0], "Forest", ZoneType.Hand);
            var bot = Bot(caster, client, seed: 3);
            game.SetAgent(caster, bot);
            game.SetTurn(caster, StepStateType.PreCombatMain);
            var action = await bot.ChoosePriorityActionAsync(game.Context(caster));
            if (expected == 0)
            {
                Assert.IsNotType<PriorityAction.CastSpell>(action);
                continue;
            }

            Assert.True(await game.ActAsync(caster, Assert.IsType<PriorityAction.CastSpell>(action)));
            Assert.Equal(expected, Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top).ChosenX);
            var discarded = game.Record<DiscardedEvent>();
            await game.ResolveAsync();
            Assert.Equal(expected, discarded.Count);
            if (cards > 1) Assert.All(discarded, item => Assert.Same(game.Players[3], item.Player));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task BothBotsPayForADiscardOnlyWhenTheTargetHoldsACard(int cards)
    {
        foreach (var client in new[] { false, true })
        {
            using var table = TestGame.AtLeastSeats(4);
            using var game = new TestGame();
            var player = game.Players[1];
            var vermin = game.Place(player, "Drainpipe Vermin");
            var swamp = (Permanent)game.Place(player, "Swamp");
            for (var i = 0; i < cards; i++) game.Place(game.Players[3], "Forest", ZoneType.Hand);
            game.SetAgent(player, Bot(player, client, seed: 3));
            var discarded = game.Record<DiscardedEvent>();

            game.Leave(vermin, ZoneType.Graveyard);
            await game.ResolveAsync();

            Assert.Equal(cards, discarded.Count);
            Assert.All(discarded, item => Assert.Same(game.Players[3], item.Player));
            Assert.Equal(cards == 1, swamp.IsTapped);
        }
    }

    // A discarded card is measured like the token that pays for it. A larger creature is worth more than one card.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BothBotsGiveUpATokenButNotALargeCreatureForOneCard(bool token)
    {
        foreach (var client in new[] { false, true })
        {
            using var table = TestGame.AtLeastSeats(4);
            using var game = new TestGame();
            var player = game.Players[1];
            game.SetTurn(player, StepStateType.PreCombatMain);
            var reader = (Permanent)game.Place(player, "Nezumi Bone-Reader");
            if (token)
            {
                await ScenarioKit.Cast(game, player, "Dragon Fodder", "1R");
                await game.ResolveAsync();
            }
            else game.Place(player, "Craw Wurm");
            game.Place(player, "Swamp");
            game.Place(game.Players[3], "Forest", ZoneType.Hand);
            var bot = Bot(player, client, seed: 3);
            game.SetAgent(player, bot);

            var action = await bot.ChoosePriorityActionAsync(game.Context(player));

            if (!token) Assert.IsNotType<PriorityAction.ActivateAbility>(action);
            else
            {
                Assert.True(await game.ActAsync(player, Assert.IsType<PriorityAction.ActivateAbility>(action)));
                Assert.True(reader.IsPresentOnBattlefield);
                await game.ResolveAsync();
                Assert.Empty(game.Players[3].Zones.Hand.CardsView);
            }
        }
    }

    private static IPlayerAgent Bot(Player player, bool client, int seed) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, Strategy: "heuristic"))
        : new HeuristicBotAgent();
}
