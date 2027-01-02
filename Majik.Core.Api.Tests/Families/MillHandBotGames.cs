using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class MillHandBotGames(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false, 5)]
    [InlineData(true, 5)]
    [InlineData(false, 6)]
    [InlineData(true, 6)]
    public async Task AContestForTheBoardCannotJustifyLosingOnTheNextDraw(bool desktop, int depth)
    {
        var deck = new[] { "Grizzly Bears", "Lightning Bolt", "Lightning Bolt", "Lightning Bolt", "Lightning Bolt", "Forest" };
        using var game = new TestGame(alice: new(Deck: deck.Take(depth).ToArray()), playersGame: true);
        var alice = game.Alice;
        var cast = game.Place(alice, "Wasteful Harvest", ZoneType.Hand);
        game.Place(alice, "Hill Giant");
        game.Place(game.Bob, "Colossal Dreadmaw");
        game.AddMana(alice, "CCG");
        game.SetAgent(alice, Bot(game, desktop, 324));

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        var played = depth == 6;
        Assert.Equal(played ? ZoneType.Graveyard : ZoneType.Hand, cast.Zone);
        Assert.Equal(played ? 1 : depth, alice.Zones.Library.Count);
        Assert.Equal(played, alice.Zones.Hand.CardsView.Any(card => card.Name == "Grizzly Bears"));
    }

    [Theory]
    [InlineData(false, "Eerie Gravestone", "CB", "Grizzly Bears")]
    [InlineData(true, "Eerie Gravestone", "CB", "Grizzly Bears")]
    [InlineData(false, "Rick Jones, Destined Sidekick", "CCC", "Rancor")]
    [InlineData(true, "Rick Jones, Destined Sidekick", "CCC", "Rancor")]
    public async Task BothBotsUseTheMillAbilitiesWithFloatingMana(bool desktop, string name, string mana, string hit)
    {
        using var game = new TestGame(alice: new(Deck: [hit, .. Enumerable.Repeat("Lightning Bolt", 8)]), playersGame: true);
        var alice = game.Alice;
        var source = (Permanent)game.Place(alice, name);
        source.ClearSummoningSickness();
        game.Place(alice, "Hill Giant");
        game.Place(game.Bob, "Colossal Dreadmaw");
        var ability = source.Abilities.OfType<ActivatedAbility>().Single();
        game.AddMana(alice, mana);
        var bot = Bot(game, desktop, 329);
        game.SetAgent(alice, bot);

        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot
            .ChoosePriorityActionAsync(game.Context(alice)).WaitAsync(HangGuard.Bound));
        Assert.Same(ability, action.Ability);
        Assert.True(await game.ActAsync(alice, action));
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(hit, Assert.Single(alice.Zones.Hand.CardsView).Name);
        Assert.Equal(5, alice.Zones.Library.Count);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AShortLibraryNeedsAUsefulPublicReturn(bool desktop, bool bomb)
    {
        using var game = new TestGame(alice: new(Deck: Enumerable.Repeat("Lightning Bolt", 4).ToArray()), playersGame: true);
        var alice = game.Alice;
        var cast = game.Place(alice, "Corpse Churn", ZoneType.Hand);
        var candidate = game.Place(alice, bomb ? "Colossal Dreadmaw" : "Memnite", ZoneType.Graveyard);
        game.Place(game.Bob, "Hill Giant");
        game.AddMana(alice, "CB");
        game.SetAgent(alice, Bot(game, desktop, 324));

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(bomb ? ZoneType.Graveyard : ZoneType.Hand, cast.Zone);
        Assert.Equal(bomb ? ZoneType.Hand : ZoneType.Graveyard, candidate.Zone);
        Assert.Equal(bomb ? 1 : 4, alice.Zones.Library.Count);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    public async Task BothBotsCompareTheLethalCounterToTheLandTheyNeed(bool desktop, int lands)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Lightning Bolt", "Lightning Bolt"]),
            bob: new(Life: 2), playersGame: true);
        var alice = game.Alice;
        for (var i = 0; i < lands; i++) game.Place(alice, "Forest");
        game.SetAgent(alice, Bot(game, desktop, 324));
        var source = (Permanent)await game.EnterAsync(alice, "Blanchwood Prowler");
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(lands == 3 ? 1 : 0, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(lands == 2, alice.Zones.Hand.Count != 0 || alice.Zones.Battlefield.CardsView.Count(card => card.Name == "Forest") > lands);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnsealPrefersTwoPublicThreatsOverAnExtraSmallCreature(bool desktop)
    {
        using var game = new TestGame(alice: new(Deck: Enumerable.Repeat("Lightning Bolt", 9).ToArray()), playersGame: true);
        var alice = game.Alice;
        game.Place(alice, "Memnite", ZoneType.Graveyard);
        var first = game.Place(alice, "Colossal Dreadmaw", ZoneType.Graveyard);
        var second = game.Place(alice, "Shivan Dragon", ZoneType.Graveyard);
        var spell = game.Place(alice, "Unseal the Necropolis", ZoneType.Hand);
        foreach (var land in new[] { "Forest", "Forest", "Mountain", "Mountain", "Swamp", "Swamp" })
            ((Permanent)game.Place(alice, land)).Tap();
        game.Place(game.Bob, "Hill Giant");
        game.AddMana(alice, "CCB");
        game.SetAgent(alice, Bot(game, desktop, 324));

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(2, alice.Zones.Hand.Count);
        Assert.Equal(ZoneType.Hand, first.Zone);
        Assert.Equal(ZoneType.Hand, second.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void MeasureReaderAndSelectorAtPoolSizes(int count)
    {
        using var game = new TestGame(playersGame: true);
        var alice = game.Alice;
        var cards = Enumerable.Range(0, count)
            .Select(i => game.Place(alice, i % 2 == 0 ? "Grizzly Bears" : "Hill Giant", ZoneType.Graveyard)).ToArray();
        var family = new InstructionSpellFamily();
        var definition = EmbeddedCardRepository.Shared.GetByName("Wasteful Harvest")!;
        var words = definition.OracleText!;
        var selection = MillHandPolicy.BestReturns(alice, cards, 2);
        Assert.Equal(Math.Min(2, count), selection.Count);
        Assert.Equal(selection.Count, selection.Distinct().Count());
        Assert.NotNull(family.Read(definition, words));

        var read = AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < count; i++) _ = family.Read(definition, words);
        }).ObservedBytes;
        var selectionBytes = AllocationMeasurement.MeasureBytes(() =>
        {
            _ = MillHandPolicy.BestReturns(alice, cards, 2);
        });
        var select = count < 2 ? selectionBytes.AtMost(0) : selectionBytes.ObservedBytes;
        output.WriteLine($"{count} inputs, reader {read} B, selector {select} B");
    }

    [Theory]
    [InlineData(348)]
    [InlineData(349)]
    [InlineData(350)]
    [InlineData(351)]
    [InlineData(352)]
    [InlineData(353)]
    [InlineData(354)]
    [InlineData(355)]
    [InlineData(356)]
    [InlineData(357)]
    public async Task ThreeNewlyPlayableSpellsResolveInASeededFourSeatGame(int seed)
    {
        var cards = new TestSeat(Deck: ["Grizzly Bears", "Grizzly Bears", "Grizzly Bears", .. Enumerable.Repeat("Forest", 13)]);
        using var game = new TestGame(cards, cards, cards, seed, dave: cards, playersGame: true);
        var names = new[] { "Wasteful Harvest", "Corpse Churn", "Unseal the Necropolis" };
        var spells = new List<ICard>();
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
            foreach (var land in new[] { "Forest", "Forest", "Forest", "Swamp", "Swamp", "Swamp" })
                game.Place(player, land);
            game.Place(player, "Hill Giant");
            game.Place(player, "Shivan Dragon", ZoneType.Graveyard);
            game.Place(player, "Colossal Dreadmaw", ZoneType.Graveyard);
            if (i < names.Length) spells.Add(game.Place(player, names[i], ZoneType.Hand));
        }
        var casts = game.Record<SpellCastEvent>();
        var moves = game.Record<CardMovedEvent>();

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 60).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.All(spells, card => Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, card)));
        Assert.All(spells, card => Assert.Contains(moves, move =>
            ReferenceEquals(move.Card, card) && move.FromZone == ZoneType.Stack && move.ToZone == ZoneType.Graveyard));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TheLastDrawSurvivesAnEntryOrAttackDecision(bool desktop, int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest", "Forest"]), playersGame: true);
        var alice = game.Alice;
        var spell = game.Place(alice, "Patient Naturalist", ZoneType.Hand);
        game.Place(game.Bob, "Hill Giant");
        game.AddMana(alice, "CCG");
        var bot = Bot(game, desktop, 333);
        game.SetAgent(alice, bot);
        var action = await bot.ChoosePriorityActionAsync(game.Context(alice)).WaitAsync(HangGuard.Bound);
        Assert.False(action is PriorityAction.CastSpell cast && cast.Card == spell);

        var attacker = (Permanent)game.Place(alice, "Szarekh, the Silent King");
        attacker.ClearSummoningSickness();
        game.SetTurn(alice, Majik.Core.StateMachine.StepStateType.DeclareAttackers);
        var plan = await bot.DeclareAttackersAsync(game.Context(alice), [attacker]).WaitAsync(HangGuard.Bound);
        Assert.Empty(plan.Attackers);
        game.Place(alice, "Forest", ZoneType.Library);
        var safe = await bot.DeclareAttackersAsync(game.Context(alice), [attacker]).WaitAsync(HangGuard.Bound);
        Assert.Single(safe.Attackers);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task ACounterBeatsAnotherSpareLand(bool desktop, int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Forest", "Lightning Bolt", "Lightning Bolt"]), playersGame: true);
        var alice = game.Alice;
        for (var i = 0; i < 8; i++) game.Place(alice, "Forest");
        game.Place(alice, "Forest", ZoneType.Hand);
        game.Place(alice, "Forest", ZoneType.Hand);
        game.SetAgent(alice, Bot(game, desktop, 334));
        var source = (Permanent)await game.EnterAsync(alice, "Blanchwood Prowler");
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TheGravestoneCanWaitForTheCreature(bool desktop, int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: Enumerable.Repeat("Forest", 10).ToArray()), playersGame: true);
        var alice = game.Alice;
        game.Place(alice, "Eerie Gravestone");
        game.Place(game.Bob, "Hill Giant");
        var bears = game.Place(alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(alice, "BG");
        var bot = Bot(game, desktop, 335);
        var action = await bot.ChoosePriorityActionAsync(game.Context(alice)).WaitAsync(HangGuard.Bound);
        Assert.Same(bears, Assert.IsType<PriorityAction.CastSpell>(action).Card);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TheMillPickSuppliesALandOrACastableCreature(bool desktop, int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        foreach (var lands in new[] { 1, 3 })
        {
            using var game = new TestGame(alice: new(Deck: ["Colossal Dreadmaw", "Forest", "Grizzly Bears",
                .. Enumerable.Repeat("Lightning Bolt", 7)]), playersGame: true);
            var alice = game.Alice;
            var wanted = alice.Zones.Library.CardsView[lands == 1 ? 1 : 2];
            for (var i = 0; i < lands; i++) ((Permanent)game.Place(alice, "Forest")).Tap();
            var spell = game.Place(alice, "Wasteful Harvest", ZoneType.Hand);
            game.AddMana(alice, "CCG");
            Assert.True(await game.CastAsync(alice, spell));
            game.SetAgent(alice, Bot(game, desktop, 336));
            await game.ResolveAsync().WaitAsync(HangGuard.Bound);
            Assert.True(wanted.Zone == ZoneType.Hand || wanted.IsPresentOnBattlefield);
        }
    }

    private static IPlayerAgent Bot(TestGame game, bool desktop, int seed) => desktop
        ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: seed, Strategy: "heuristic"))
        : new HeuristicBotAgent();
}
