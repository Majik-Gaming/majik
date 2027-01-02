using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class PlayersDiscardReleaseGames
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsCountTheOpponentsDrawBeforeTheDiscard(bool desktop)
    {
        using var game = new TestGame(seed: 17);
        var you = game.Alice;
        foreach (var seat in game.Players)
        {
            for (var i = 0; i < 8; i++) game.Place(seat, "Island", ZoneType.Library);
            for (var i = 0; i < (seat == you ? 1 : 3); i++) game.Place(seat, "Craw Wurm", ZoneType.Hand);
        }
        game.Place(you, "Urza's Guilt", ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "CCUB");
        var agent = Bot(you, desktop, 17);
        game.SetAgent(you, agent);

        // Each loses one card from their old hand and four life. The caster also spends the spell.
        Assert.IsType<PriorityAction.PassAction>(await agent.ChoosePriorityActionAsync(game.Context(you)));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsAvoidDrawingFromAnEmptyLibraryOnEntryOrOnAHit(bool desktop, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(seed: 17);
        var you = game.Alice;
        foreach (var seat in game.Players)
            for (var i = 0; i < (seat == you ? 1 : 12); i++) game.Place(seat, "Island", ZoneType.Library);
        var mage = (Permanent)game.Place(you, "Dragon Mage");
        mage.ClearSummoningSickness();
        var agent = Bot(you, desktop, 17);
        game.SetAgent(you, agent);
        game.SetTurn(you, StepStateType.DeclareAttackers);
        Assert.Empty((await agent.DeclareAttackersAsync(game.Context(you), [mage])).Attackers);

        game.SetTurn(you);
        var entrant = game.Place(you, "Noggle Ransacker", ZoneType.Hand);
        game.AddMana(you, "CCU");
        Assert.IsType<PriorityAction.PassAction>(await agent.ChoosePriorityActionAsync(game.Context(you)));

        for (var i = 0; i < 11; i++) game.Place(you, "Island", ZoneType.Library);
        game.SetTurn(you, StepStateType.DeclareAttackers);
        Assert.Same(mage, Assert.Single((await agent.DeclareAttackersAsync(game.Context(you), [mage])).Attackers).Attacker);
        game.SetTurn(you);
        game.AddMana(you, "CCU");
        var cast = Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(entrant, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Equal(10, you.Zones.Library.Count);
    }

    [Theory]
    [InlineData("Stupor", 3, true)]
    [InlineData("Mind Sludge", 5, false)]
    public async Task AJoinedOrCountedDiscardResolvesInAFourBotGame(string name, int lands, bool desktop)
    {
        const int seed = 17;
        var deck = new TestSeat(Deck: Enumerable.Repeat("Swamp", 8).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        var caster = Bot(game.Alice, desktop, seed);
        foreach (var (seat, index) in game.Players.Select((seat, index) => (seat, index)))
        {
            game.SetAgent(seat, index == 0 ? caster : Bot(seat, desktop == (index % 2 == 0), seed + index));
            game.Place(seat, "Grizzly Bears");
        }
        for (var land = 0; land < lands; land++) game.Place(game.Alice, "Swamp");
        foreach (var card in new[] { "Island", "Mountain", "Forest" }) game.Place(game.Bob, card, ZoneType.Hand);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        var discards = game.Record<DiscardedEvent>();

        if (desktop)
        {
            game.SetTurn(game.Alice);
            game.AddMana(game.Alice, $"{lands - 1}B");
            var action = await caster.ChoosePriorityActionAsync(game.Context(game.Alice));
            Assert.Same(spell, Assert.IsType<PriorityAction.CastSpell>(action).Card);
            Assert.True(await game.ActAsync(game.Alice, action));
            await game.ResolveAsync();
        }

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 30).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.Contains(casts, cast => cast.Spell.Card == spell);
        Assert.Equal(name == "Stupor" ? 2 : 3, discards.Count(discard => discard.Player == game.Bob));
    }

    [Theory]
    [InlineData(false, 2, true, false)]
    [InlineData(true, 2, true, false)]
    [InlineData(false, 4, true, false)]
    [InlineData(true, 4, true, false)]
    [InlineData(false, 4, true, true)]
    [InlineData(true, 4, true, true)]
    [InlineData(false, 4, false, false)]
    [InlineData(true, 4, false, false)]
    public async Task BothBotsAimStuporByPublicHandSizeOrHoldIt(bool desktop, int seats, bool opponentsHaveCards,
        bool swapUnseenCards)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(seed: 17);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.Place(you, "Grizzly Bears");
        game.Place(foe, "Hill Giant");
        var spell = game.Place(you, "Stupor", ZoneType.Hand);
        if (opponentsHaveCards)
        {
            var hidden = swapUnseenCards ? new[] { "Grizzly Bears", "Lightning Bolt", "Counterspell" }
                : new[] { "Swamp", "Forest", "Island" };
            foreach (var name in hidden) game.Place(foe, name, ZoneType.Hand);
        }
        game.SetTurn(you);
        game.AddMana(you, "CCB");
        var agent = Bot(you, desktop, 17);
        game.SetAgent(you, agent);

        var action = await agent.ChoosePriorityActionAsync(game.Context(you));
        if (!opponentsHaveCards)
        {
            Assert.IsType<PriorityAction.PassAction>(action);
            return;
        }

        Assert.Same(spell, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        var discarded = game.Record<DiscardedEvent>();
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        Assert.Equal(2, discarded.Count);
        Assert.All(discarded, card => Assert.Same(foe, card.Player));
    }

    [Theory]
    [InlineData(false, 2, false)]
    [InlineData(true, 2, false)]
    [InlineData(false, 4, false)]
    [InlineData(true, 4, false)]
    [InlineData(false, 2, true)]
    [InlineData(true, 2, true)]
    [InlineData(false, 4, true)]
    [InlineData(true, 4, true)]
    public async Task BothBotsUseTheBrokersDrawAndDiscardWhenItCanDeckAnOpponent(bool desktop, int seats, bool decks)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(seed: 17);
        var you = game.Alice;
        var foe = game.Players[^1];
        var broker = (Permanent)game.Place(you, "Cephalid Broker");
        broker.ClearSummoningSickness();
        foreach (var player in game.Players)
        {
            game.Place(player, "Grizzly Bears");
            if (decks && player == foe) continue;
            for (var i = 0; i < 4; i++) game.Place(player, "Island", ZoneType.Library);
        }
        if (decks)
        {
            game.Place(foe, "Forest", ZoneType.Hand);
            game.Place(foe, "Swamp", ZoneType.Hand);
        }
        game.SetTurn(you);
        var agent = Bot(you, desktop, 17);
        game.SetAgent(you, agent);

        var action = await agent.ChoosePriorityActionAsync(game.Context(you));
        if (!decks)
        {
            Assert.IsType<PriorityAction.PassAction>(action);
            return;
        }

        Assert.Same(broker, Assert.IsType<PriorityAction.ActivateAbility>(action).Ability.Source);
        var discarded = game.Record<DiscardedEvent>();
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        Assert.Equal(2, discarded.Count);
        Assert.All(discarded, entry => Assert.Same(foe, entry.Player));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsAimDiscardAndMillAtAnOpponentOrHoldIt(bool desktop, int seats)
    {
        foreach (var (hasCard, library) in new[] { (true, 5), (false, 5), (false, 1) })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = new TestGame(seed: 17);
            var you = game.Alice;
            var foe = game.Players[^1];
            var spell = game.Place(you, "Horrifying Revelation", ZoneType.Hand);
            foreach (var seat in game.Players)
                for (var i = 0; i < (seat == foe ? library : 5); i++)
                    game.Place(seat, "Island", ZoneType.Library);
            if (hasCard) game.Place(foe, "Forest", ZoneType.Hand);
            game.SetTurn(you);
            game.AddMana(you, "B");
            var agent = Bot(you, desktop, 17);
            game.SetAgent(you, agent);

            var action = await agent.ChoosePriorityActionAsync(game.Context(you));
            if (!hasCard && library > 1)
            {
                Assert.IsType<PriorityAction.PassAction>(action);
                continue;
            }
            var discarded = game.Record<DiscardedEvent>();
            Assert.True(action is PriorityAction.CastSpell, $"Opponent hand present: {hasCard}, library size: {library}");
            Assert.Same(spell, Assert.IsType<PriorityAction.CastSpell>(action).Card);
            Assert.True(await game.ActAsync(you, action));
            await game.ResolveAsync();
            if (hasCard) Assert.Same(foe, Assert.Single(discarded).Player);
            else Assert.Empty(discarded);
            Assert.Equal(library - 1, foe.Zones.Library.Count);
        }
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsUseGroupDrawAndDiscardForAHandAdvantage(bool desktop, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(seed: 17);
        var you = game.Alice;
        var broker = (Permanent)game.Place(you, "Lore Broker");
        broker.ClearSummoningSickness();
        var spell = game.Place(you, "Urza's Guilt", ZoneType.Hand);
        foreach (var seat in game.Players)
        {
            for (var i = 0; i < 5; i++) game.Place(seat, "Island", ZoneType.Library);
            if (seat != you)
                for (var i = 0; i < 3; i++) game.Place(seat, "Forest", ZoneType.Hand);
        }
        game.SetTurn(you);
        var agent = Bot(you, desktop, 17);
        game.SetAgent(you, agent);
        Assert.IsType<PriorityAction.PassAction>(await agent.ChoosePriorityActionAsync(game.Context(you)));

        game.AddMana(you, "CCUB");
        var action = await agent.ChoosePriorityActionAsync(game.Context(you));
        Assert.Same(spell, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        Assert.Equal(0, you.Zones.Hand.Count);
        Assert.All(game.Players, seat =>
        {
            Assert.Equal(3, seat.Zones.Library.Count);
            if (seat != you) Assert.Equal(2, seat.Zones.Hand.Count);
        });
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsWeighTheHandTheyWouldSacrificeTheMagusToReplace(bool desktop, int seats)
    {
        foreach (var fullOwnHand in new[] { true, false })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = new TestGame(seed: 17);
            var you = game.Alice;
            var magus = (Permanent)game.Place(you, "Magus of the Wheel");
            magus.ClearSummoningSickness();
            foreach (var seat in game.Players)
            {
                for (var i = 0; i < 9; i++) game.Place(seat, "Grizzly Bears", ZoneType.Library);
                if ((seat == you) == fullOwnHand)
                    for (var i = 0; i < 7; i++) game.Place(seat, "Grizzly Bears", ZoneType.Hand);
            }
            game.SetTurn(you);
            game.AddMana(you, "CR");
            var agent = Bot(you, desktop, 17);
            game.SetAgent(you, agent);

            var action = await agent.ChoosePriorityActionAsync(game.Context(you));
            if (fullOwnHand)
            {
                Assert.IsType<PriorityAction.PassAction>(action);
                Assert.Equal(ZoneType.Battlefield, magus.Zone);
                continue;
            }
            Assert.Same(magus, Assert.IsType<PriorityAction.ActivateAbility>(action).Ability.Source);
            Assert.True(await game.ActAsync(you, action));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, magus.Zone);
            Assert.All(game.Players, seat => Assert.Equal(7, seat.Zones.Hand.Count));
        }
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsLootTheirOwnSurplusLands(bool desktop, int seats)
    {
        foreach (var name in new[] { "Cephalid Looter", "Cephalid Broker", "Reckless Scholar" })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = new TestGame(seed: 17);
            var you = game.Alice;
            var looter = (Permanent)game.Place(you, name);
            looter.ClearSummoningSickness();
            foreach (var seat in game.Players)
                for (var i = 0; i < 5; i++) game.Place(seat, "Grizzly Bears", ZoneType.Library);
            for (var i = 0; i < 7; i++) game.Place(you, "Island", ZoneType.Hand);
            game.SetTurn(game.Players[^1], StepStateType.End);
            var agent = Bot(you, desktop, 17);
            game.SetAgent(you, agent);
            var discarded = game.Record<DiscardedEvent>();

            var action = await agent.ChoosePriorityActionAsync(game.Context(you));
            Assert.Same(looter, Assert.IsType<PriorityAction.ActivateAbility>(action).Ability.Source);
            Assert.True(await game.ActAsync(you, action));
            await game.ResolveAsync();
            var draws = name == "Cephalid Broker" ? 2 : 1;
            Assert.Equal(5 - draws, you.Zones.Library.Count);
            Assert.Equal(draws, discarded.Count);
            Assert.All(discarded, entry => Assert.Same(you, entry.Player));
        }
    }

    private static IPlayerAgent Bot(Player seat, bool desktop, int seed) => desktop
        ? new BotPlayerAgent(seat, new BotConfig("Discard", RandomSeed: seed, Strategy: "heuristic"))
        : new HeuristicBotAgent();
}
