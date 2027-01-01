using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.StateMachine;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CardsByNameInAGameTests
{
    [Fact]
    public async Task BothNamedSpellsGetCastInASeededFourBotGame()
    {
        const int seed = 181;
        const string draw = "Accumulated Knowledge";
        const string search = "Squadron Hawk";
        var deck = new TestSeat(Deck: Enumerable.Repeat("Wastes", 13).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            game.SetAgent(seat, i % 2 == 0
                ? BotSeat.Create(seat, "Default", seed + i, "heuristic")
                : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe()));
        }

        var drawSpell = game.Place(game.Alice, draw, ZoneType.Hand);
        var searchSpell = game.Place(game.Bob, search, ZoneType.Hand);
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Plains");
        game.Place(game.Bob, "Plains");
        game.Place(game.Bob, "Hill Giant");
        game.Place(game.Carol, draw, ZoneType.Graveyard);
        game.Place(game.Bob, search, ZoneType.Library);
        var casts = game.Record<SpellCastEvent>();
        var reveals = game.Record<CardRevealedEvent>();

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 40).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, drawSpell));
        Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, searchSpell));
        Assert.Contains(reveals, show => show.Player == game.Bob && show.Card.Name == search);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsCountPublicGraveyardsBeforeDrawingTheirLibraryDown(bool clientBot)
    {
        const string name = "Accumulated Knowledge";
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame(seed: 173);
        var you = game.Alice;
        var opponent = game.Players[^1];
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Default", 173, "heuristic")
            : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe());
        game.SetAgent(you, bot);
        game.Place(you, "Grizzly Bears");
        game.Place(opponent, "Hill Giant");
        game.Place(opponent, name, ZoneType.Graveyard);
        game.Place(you, name, ZoneType.Graveyard);
        var spell = game.Place(you, name, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "1U");
        for (var i = 0; i < 2; i++) game.Place(you, "Island", ZoneType.Library);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        for (var i = 0; i < 3; i++) game.Place(you, "Forest", ZoneType.Library);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, cast.Card);
        var draws = game.Record<CardDrawnEvent>();
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Equal(3, draws.Count(draw => draw.Player == you));
        Assert.Equal(2, you.Zones.Library.Count);
        Assert.True(you.IsInGame);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAimCountedDamageAtTheOpposingCreatureItCanKill(bool clientBot)
    {
        const string name = "Flame Burst";
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame(seed: 191);
        var you = game.Alice;
        var opponent = game.Players[^1];
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Default", 191, "heuristic")
            : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe());
        game.SetAgent(you, bot);
        var friendly = game.Place(you, "Grizzly Bears");
        var enemy = game.Place(opponent, "Spined Wurm");
        game.Place(you, name, ZoneType.Graveyard);
        game.Place(opponent, name, ZoneType.Graveyard);
        var spell = game.Place(you, name, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "1R");

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        var pending = Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top);
        Assert.Same(enemy, Assert.Single(pending.ChosenTargets));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, enemy.Zone);
        Assert.Equal(ZoneType.Battlefield, friendly.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsUseANameCountToTurnALosingBlockIntoAWin(bool clientBot)
    {
        const string name = "Muscle Burst";
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame(seed: 193);
        var you = game.Alice;
        var opponent = game.Players[^1];
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Default", 193, "heuristic")
            : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe());
        game.SetAgent(you, bot);
        var blocker = (Permanent)game.Place(you, "Grizzly Bears");
        var spectator = (Permanent)game.Place(you, "Rumbling Baloth");
        var attacker = (Permanent)game.Place(opponent, "Honey Mammoth");
        attacker.ClearSummoningSickness();
        game.Place(you, name, ZoneType.Graveyard);
        game.Place(opponent, name, ZoneType.Graveyard);
        var spell = game.Place(you, name, ZoneType.Hand);
        game.SetTurn(opponent, StepStateType.DeclareAttackers);
        LiveAttack.Declare(opponent, you, attacker);
        LiveAttack.Block(blocker, attacker);
        game.SetTurn(opponent, StepStateType.DeclareBlockers);
        game.AddMana(you, "1G");

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        var pending = Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top);
        Assert.Same(blocker, Assert.Single(pending.ChosenTargets));
        await game.ResolveAsync();

        Assert.Equal(7, blocker.GetEffectivePower());
        Assert.Equal(7, blocker.GetEffectiveToughness());
        Assert.Equal(4, spectator.GetEffectivePower());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsCastTheSearchAndTakeUsefulCardsFromTheirOwnLibrary(bool clientBot)
    {
        const string name = "Squadron Hawk";
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame(seed: 179);
        var you = game.Alice;
        var opponent = game.Players[^1];
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Default", 179, "heuristic")
            : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe());
        game.SetAgent(you, bot);
        game.Place(you, "Grizzly Bears");
        game.Place(opponent, "Walking Corpse");
        var spell = game.Place(you, name, ZoneType.Hand);
        game.Place(you, "Plains", ZoneType.Library);
        game.Place(you, name, ZoneType.Library);
        game.Place(you, name, ZoneType.Library);
        var hidden = game.Place(opponent, name, ZoneType.Library);
        game.SetTurn(you);
        game.AddMana(you, "1W");

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, spell.Zone);
        Assert.Equal(2, you.Zones.Hand.GetCards().Count(card => card.Name == name));
        Assert.Contains(hidden, opponent.Zones.Library.GetCards());
    }

    [Theory]
    [InlineData(false, "Feast of Flesh", "B")]
    [InlineData(true, "Feast of Flesh", "B")]
    [InlineData(false, "Tendrils of Corruption", "3B")]
    [InlineData(true, "Tendrils of Corruption", "3B")]
    public async Task BothBotsDrainAnOpposingCreatureEvenWhenItSurvivesAndNeverTheirOwn(bool clientBot, string name, string mana)
    {
        foreach (var hasTarget in new[] { true, false })
        {
            using var game = new TestGame(carol: new(), dave: new(), seed: 197);
            var you = game.Alice;
            IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Default", 197, "heuristic")
                : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe());
            game.SetAgent(you, bot);
            game.Place(you, "Grizzly Bears");
            game.Place(you, "Swamp");
            var enemy = hasTarget ? game.Place(game.Carol, "Craw Wurm") : null;
            var spell = game.Place(you, name, ZoneType.Hand);
            game.SetTurn(you);
            game.AddMana(you, mana);

            var action = await bot.ChoosePriorityActionAsync(game.Context(you));
            if (enemy is null)
            {
                Assert.IsType<PriorityAction.PassAction>(action);
                continue;
            }
            var cast = Assert.IsType<PriorityAction.CastSpell>(action);
            Assert.Same(spell, cast.Card);
            Assert.True(await game.ActAsync(you, cast));
            Assert.Same(enemy, Assert.Single(Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top).ChosenTargets));
            await game.ResolveAsync();
            Assert.Equal(21, you.LifeTotal);
        }
    }

    [Theory]
    [InlineData(false, "Elvish Clancaller", "4GG", "Elvish Clancaller")]
    [InlineData(true, "Elvish Clancaller", "4GG", "Elvish Clancaller")]
    [InlineData(false, "Bogbrew Witch", "2", "Bubbling Cauldron")]
    [InlineData(true, "Bogbrew Witch", "2", "Bubbling Cauldron")]
    [InlineData(false, "Renowned Weaponsmith", "U", "Vial of Dragonfire")]
    [InlineData(true, "Renowned Weaponsmith", "U", "Vial of Dragonfire")]
    public async Task BothBotsStopPayingForASearchOnceTheirDeckHoldsNoCardOfThatName(
        bool clientBot, string name, string mana, string sought)
    {
        using var game = new TestGame(alice: new(Deck: [sought, "Wastes", "Wastes", "Wastes"]), seed: 199);
        var you = game.Alice;
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Default", 199, "heuristic")
            : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe());
        game.SetAgent(you, bot);
        ((Permanent)game.Place(you, name)).ClearSummoningSickness();
        game.SetTurn(game.Bob, StepStateType.End);
        game.AddMana(you, mana);

        Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        var last = you.Zones.Library.GetCards().Single(card => card.Name == sought);
        game.Services.Zones.MoveCard(last, ZoneType.Library, ZoneType.Graveyard);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
    }
}
