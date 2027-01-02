using Majik.Core.Api.Tests.NodePilot;
using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class CountedTokenBatchesInAGameTests
{
    [Theory]
    [InlineData("Elven Ambush", 2, false)]
    [InlineData("Elven Ambush", 4, true)]
    [InlineData("Elvish Promenade", 2, false)]
    [InlineData("Elvish Promenade", 4, true)]
    public async Task ElvesCountAtResolutionAndEnterInOneBatch(string name, int seats, bool doubleTokens)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, "Llanowar Elves");
        game.Place(you, "Llanowar Elves");
        var removed = game.Place(you, "Llanowar Elves");
        game.Place(game.Bob, "Llanowar Elves");
        if (doubleTokens) await ScenarioKit.PutReplacement(game, you, "Parallel Lives");

        var spell = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, "3G");
        Assert.True(await game.CastAsync(you, spell),
            $"{CardImplementation.RefusalOf(spell)?.Reason} {string.Join(" ", game.Script(you).ActionsReversed)}");
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", removed);
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, removed.Zone);
        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield
            && move.Card is Permanent { IsToken: true }).ToArray();
        Assert.Equal(doubleTokens ? 4 : 2, entries.Length);
        Assert.NotNull(Assert.Single(entries.Select(move => move.Simultaneous).Distinct()));
        Assert.All(entries, move =>
        {
            var token = Assert.IsAssignableFrom<Permanent>(move.Card);
            Assert.Equal("Elf Warrior Token", token.Name);
            Assert.Same(you, token.Controller);
        });
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BotsPassWithNoElvesAndCastForTheirOwnElf(int seats, bool shipped)
    {
        foreach (var hasElf in new[] { false, true })
        {
            await PlayWithHiddenCards("Wrath of God", "Island", hasElf);
            await PlayWithHiddenCards("Island", "Wrath of God", hasElf);
        }

        async Task PlayWithHiddenCards(string inHand, string inLibrary, bool hasElf)
        {
            using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, seed: 661);
            var you = game.Alice;
            game.SetTurn(you);
            var spell = game.Place(you, "Elven Ambush", ZoneType.Hand);
            game.Place(game.Bob, "Llanowar Elves");
            game.Place(you, "Grizzly Bears");
            if (hasElf) game.Place(you, "Llanowar Elves");
            game.AddMana(you, "3G");
            game.Place(game.Bob, inHand, ZoneType.Hand);
            game.Place(game.Bob, inLibrary, ZoneType.Library);
            IPlayerAgent bot = shipped
                ? new BotPlayerAgent(you, new BotConfig("Burn", RandomSeed: 661, PrioritySearchEnabled: false))
                : new HeuristicBotAgent();

            var action = await bot.ChoosePriorityActionAsync(game.Context(you));
            if (!hasElf)
            {
                Assert.IsNotType<PriorityAction.CastSpell>(action);
                return;
            }
            var choice = Assert.IsType<PriorityAction.CastSpell>(action);
            Assert.Same(spell, choice.Card);
            Assert.True(await game.ActAsync(you, choice));
            await game.ResolveAsync();
            Assert.Single(you.Zones.Battlefield.CardsView.OfType<Permanent>(), token => token.IsToken);
        }
    }

    [Theory]
    [InlineData("Elven Ambush", true)]
    [InlineData("Elvish Promenade", false)]
    public async Task SeededFourBotGameCastsAndResolvesAnElfBatch(string name, bool shipped)
    {
        const int seed = 661;
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        var you = game.Alice;
        for (var index = 0; index < game.Players.Count; index++)
        {
            var player = game.Players[index];
            game.SetAgent(player, shipped == (index % 2 == 0)
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + index, Strategy: "heuristic"))
                : new HeuristicBotAgent());
            game.Place(player, "Grizzly Bears");
        }
        game.Place(you, "Llanowar Elves");
        for (var i = 0; i < 4; i++) game.Place(you, "Forest");
        var spell = game.Place(you, name, ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        var moves = game.Record<CardMovedEvent>();

        var result = await game.PlayOnAsync(you, turn: 1, lastTurn: 8).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.Contains(casts, cast => cast.Spell.Card == spell);
        Assert.Contains(moves, move => move.ToZone == ZoneType.Battlefield
            && move.Card is Permanent { Name: "Elf Warrior Token", IsToken: true } && move.LkiController == you);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FlurryCountsAnUndeclaredAttackerAndProducesBlockers(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var defender = game.Alice;
        var attacker = game.Bob;
        game.SetTurn(attacker, StepStateType.DeclareAttackers);
        var declared = (Permanent)game.Place(attacker, "Grizzly Bears");
        var combat = LiveAttack.Declare(attacker, defender, declared);
        var inserted = (Permanent)game.Place(attacker, "Grizzly Bears");
        inserted.MarkAsToken();
        combat.PutAttacking(inserted, AttackTarget.Player(defender));
        game.Place(attacker, "Hill Giant");
        game.Place(defender, "Grizzly Bears");

        await ScenarioKit.Cast(game, defender, "Flurry of Wings", "GWU");
        await game.ResolveAsync();

        var blockers = defender.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(2, blockers.Length);
        Assert.All(blockers, token => Assert.True(CombatAbilities.HasFlying(token)));
        LiveAttack.Block(blockers[0], inserted);
        Assert.True(inserted.IsBlocked());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ConvergeCountsTheActualPaymentButNoPaymentForTheCopy(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        game.SetTurn(you);
        await ScenarioKit.Cast(game, you, "Unified Front", "WUBC");
        await ScenarioKit.Cast(game, game.Bob, "Twincast", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();
        Assert.Equal(3, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken));
        Assert.DoesNotContain(game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 3)]
    public async Task BrasssBountyCountsOnlyControlledLandsInOneBatch(int seats, int lands)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        for (var i = 0; i < lands; i++)
            ScenarioKit.Steal(game, game.Bob, you, "Forest");
        game.Place(you, "Grizzly Bears");
        foreach (var foe in game.Players.Where(seat => seat != you))
            game.Place(foe, "Forest");

        var moves = game.Record<CardMovedEvent>();
        var spell = await ScenarioKit.Cast(game, you, "Brass's Bounty", "6R");
        Assert.Equal("{6}{R}", spell.ManaCost);
        Assert.True(spell.HasType(CardType.Sorcery));
        Assert.Same(you, spell.Owner);
        await game.ResolveAsync();

        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield
            && move.Card is Permanent { IsToken: true }).ToArray();
        Assert.Equal(lands, entries.Length);
        if (lands > 0) Assert.NotNull(Assert.Single(entries.Select(move => move.Simultaneous).Distinct()));
        Assert.All(entries, move =>
        {
            var token = Assert.IsAssignableFrom<Permanent>(move.Card);
            Assert.Equal("Treasure Token", token.Name);
            Assert.Same(you, token.Controller);
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task CountsEachCardOnceEvenWithBothSpellTypes(int cards)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var both = CardDefinition.Sorcery("Fixture both spell types", "").WithType(CardType.Instant).Build();
        for (var i = 0; i < cards; i++)
            game.Place(you, DefinitionBuild.Build(both, you), ZoneType.Graveyard);
        game.Place(game.Bob, "Shock", ZoneType.Graveyard);
        game.Place(you, "Island", ZoneType.Graveyard);

        await ScenarioKit.Cast(game, you, "Rise from the Tides", "5U");
        await game.ResolveAsync();

        var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(cards, tokens.Length);
        Assert.All(tokens, token => Assert.True(token.IsTapped));
    }
}
