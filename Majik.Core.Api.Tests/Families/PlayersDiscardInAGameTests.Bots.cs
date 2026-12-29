using Majik.Bot;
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
    [InlineData("Hymn to Tourach", "BB", 17)]
    [InlineData("Delirium Skeins", "2B", 32)]
    public async Task NewDiscardSpellsResolveInASeededFourBotGame(string name, string mana, int seed)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Swamp", 24).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        var caster = game.Alice;
        var spell = game.Place(caster, name, ZoneType.Hand);
        var casterBot = Bot(caster, client: true, seed);
        foreach (var seat in game.Players)
            game.SetAgent(seat, seat == caster ? casterBot : Bot(seat, client: false, seed));
        foreach (var seat in game.Players.Skip(1))
            for (var i = 0; i < 5; i++) game.Place(seat, "Swamp", ZoneType.Hand);
        var castCount = 0;
        var discarded = game.Record<DiscardedEvent>();
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.SpellCastEvent>(item =>
        {
            if (item.Spell.Card == spell) castCount++;
        });
        game.AddMana(caster, mana);

        await game.PlayOnAsync(caster, turn: 1, lastTurn: 5).WaitAsync(HangGuard.Bound);

        Assert.Equal(1, castCount);
        Assert.Equal(name == "Hymn to Tourach" ? 2 : 9, discarded.Count);
        Assert.All(discarded, item => Assert.NotSame(caster, item.Player));
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    private static IPlayerAgent Bot(Player player, bool client, int seed) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, Strategy: "heuristic"))
        : new HeuristicBotAgent();
}
