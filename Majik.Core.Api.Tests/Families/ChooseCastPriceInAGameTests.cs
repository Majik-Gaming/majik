using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game.Offering;
using Majik.Core.Primitives;
using StackSpell = Majik.Core.Spells.Spell;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ChooseCastPriceInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyTheChosenMerfolkIsPublicUntilTheSpellLeavesTheStack(bool fourSeats)
    {
        using var game = fourSeats ? new TestGame(carol: new(), dave: new()) : new TestGame();
        var spell = game.Place(game.Alice, "Silvergill Adept", ZoneType.Hand);
        var drawn = game.Place(game.Alice, "Island", ZoneType.Library);
        var hidden = game.Place(game.Alice, "Merfolk of the Pearl Trident", ZoneType.Hand);
        var chosen = game.Place(game.Alice, "Silvergill Mentor", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{U}");
        var events = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueueChoice(options =>
        {
            Assert.Equal(2, options.Count);
            Assert.Contains(hidden, options);
            Assert.Contains(chosen, options);
            return [chosen];
        });

        Assert.True(await game.CastAsync(game.Alice, spell));

        Assert.Same(chosen, Assert.Single(events).Card);
        foreach (var opponent in game.Players.Where(player => player != game.Alice))
        {
            Assert.True(HandReveals.IsVisibleTo(chosen, opponent));
            Assert.False(HandReveals.IsVisibleTo(hidden, opponent));
        }

        await game.ResolveAsync();
        Assert.False(HandReveals.IsVisibleTo(chosen, game.Bob));
        Assert.Equal(ZoneType.Hand, drawn.Zone);
    }

    [Fact]
    public async Task ManaPrintedFirstIsOfferedFirstAndPreservesThePermanent()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Annihilating Glare", ZoneType.Hand);
        var fodder = game.Place(game.Alice, "Memnite");
        var target = game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "{4}{B}");
        game.Script(game.Alice).QueueChoice(items =>
        {
            var options = items.Cast<CostOption>().ToArray();
            Assert.Equal(["pay {4}", "sacrifice an artifact or creature"], options.Select(option => option.Label));
            return [options[0]];
        });

        var reversed = game.Record<CastReversedEvent>();
        Assert.Null(new OfferDryRun(game.Context(game.Alice), game.Services.Effects).WhyNotCast(spell, null, null));
        Assert.True(await game.CastAsync(game.Alice, spell, target), string.Join("; ", reversed.Select(item => item.Reason)));
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.True(fodder.IsPresentOnBattlefield);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, target.Zone);
    }

    [Fact]
    public async Task ManaBranchGetsTheDiscountWithoutRevealingACard()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Silvergill Adept", ZoneType.Hand);
        var merfolk = game.Place(game.Alice, "Silvergill Mentor", ZoneType.Hand);
        game.Place(game.Alice, "Sapphire Medallion");
        game.AddMana(game.Alice, "{3}{U}");
        var events = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueueChoice(items => [items.OfType<CostOption>().Single(option => option.IsMana)]);

        Assert.True(await game.CastAsync(game.Alice, spell));

        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.Empty(events);
        Assert.False(HandReveals.IsVisibleTo(merfolk, game.Bob));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheOnlyTreasureCannotPayForManaAndForTheSacrifice(bool enoughManaForOtherBranch)
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Annihilating Glare", ZoneType.Hand);
        var target = game.Place(game.Bob, "Grizzly Bears");
        var treasure = Core.Tokens.TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        if (enoughManaForOtherBranch) game.AddMana(game.Alice, "{4}");
        var asked = false;
        var script = game.Script(game.Alice);
        script.OtherDeclarativeChoice = request =>
        {
            asked |= request.Intent == BotIntent.CostOption;
            return null;
        };
        if (enoughManaForOtherBranch) script.QueueManaFrom(treasure);

        Assert.Equal(enoughManaForOtherBranch, await game.CastAsync(game.Alice, spell, target));

        Assert.False(asked);
        Assert.Equal(!enoughManaForOtherBranch, treasure.IsPresentOnBattlefield);
    }

    [Fact]
    public async Task RevealChoiceCanBeCounteredWithoutShowingTheOtherHandCard()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var spell = game.Place(game.Alice, "Silvergill Adept", ZoneType.Hand);
        var card = game.Place(game.Alice, "Merfolk of the Pearl Trident", ZoneType.Hand);
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{U}");
        game.AddMana(game.Bob, "{U}{U}");

        Assert.True(await game.CastAsync(game.Alice, spell));
        var cast = Assert.IsType<StackSpell>(game.Services.Stack.Top);
        var paid = Assert.Single(cast.PaidObjects);
        Assert.Equal(ObjectCostAction.Reveal, paid.Action);
        Assert.Equal(card.Ref, Assert.Single(paid.Objects).Object);
        Assert.True(HandReveals.IsVisibleTo(card, game.Players[^1]));
        Assert.True(await game.CastAsync(game.Bob, counter, cast));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.False(HandReveals.IsVisibleTo(card, game.Players[^1]));
    }

    [Fact]
    public async Task LosingTheSelectedRevealDoesNotSpendTheOtherBranch()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Silvergill Adept", ZoneType.Hand);
        var first = game.Place(game.Alice, "Merfolk of the Pearl Trident", ZoneType.Hand);
        var second = game.Place(game.Alice, "Silvergill Mentor", ZoneType.Hand);
        game.AddMana(game.Alice, "{4}{U}");
        var events = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueueChoice(items => [items.OfType<CostOption>().Single(option => !option.IsMana)]);
        game.Script(game.Alice).QueueChoice(items =>
        {
            Assert.Contains(second, items);
            game.Services.Zones.MoveCard(first, ZoneType.Hand, ZoneType.Exile);
            game.Services.Zones.MoveCard(first, ZoneType.Exile, ZoneType.Hand);
            return [first];
        });

        await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(game.Alice, spell));
        Assert.Equal(ZoneType.Hand, spell.Zone);
        Assert.Equal(5, game.Alice.ManaPool.Total);
        Assert.Empty(events);
    }

    [Fact]
    public async Task ReversingTheCastAfterPaymentStartsClosesTheRevealWindow()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var player = game.Alice;
        var spell = game.Place(player, new Instant("Reveal and sacrifice", "{U}"), ZoneType.Hand);
        var merfolk = game.Place(player, "Merfolk of the Pearl Trident", ZoneType.Hand);
        var fodder = game.Place(player, "Memnite");
        var definition = SpellDefinition.Of() with
        {
            AdditionalCosts = [new CostDef.RevealCastCard(CardSubtype.Merfolk).AsAdditionalCost(), new SacrificeACreatureAdditionalCost()],
        };
        var flow = new SpellCastFlow(game.Services.Stack, game.Services.Zones, game.Services.EventBus);
        game.AddMana(player, "{U}");
        var seenBy = new List<Player>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(_ =>
        {
            seenBy.AddRange(game.Players.Where(opponent => opponent != player && HandReveals.IsVisibleTo(merfolk, opponent)));
            game.Leave(fodder, ZoneType.Exile);
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() => flow.CastAsync(player, spell, definition,
            game.Script(player), game.Context(), payment: CastPayment.InFlow(PaymentContext.For(player))));

        Assert.Equal(3, seenBy.Count);
        Assert.All(seenBy, opponent => Assert.False(HandReveals.IsVisibleTo(merfolk, opponent)));
        Assert.Equal(ZoneType.Hand, spell.Zone);
        Assert.Equal(1, player.ManaPool.Total);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChooseWhetherToForageAndHowToForage(bool food)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var spell = game.Place(game.Alice, "Feed the Cycle", ZoneType.Hand);
        var target = game.Place(game.Bob, "Grizzly Bears");
        var foodToken = Fx.CreateFood(game.Alice, game.Services.Zones);
        var cards = Enumerable.Range(0, 3).Select(_ => game.Place(game.Alice, "Forest", ZoneType.Graveyard)).ToArray();
        game.AddMana(game.Alice, "{1}{B}{B}");
        game.Script(game.Alice).QueueChoice(items =>
        {
            var options = items.Cast<CostOption>().ToArray();
            Assert.Equal(["forage", "pay {B}"], options.Select(option => option.Label));
            return [options[0]];
        });
        game.Script(game.Alice).QueueChoice(items =>
        {
            var options = items.Cast<CostOption>().ToArray();
            Assert.Equal(2, options.Length);
            return [options.Single(option => option.Label.StartsWith(food ? "sacrifice " : "exile ", StringComparison.Ordinal))];
        });

        var reversed = game.Record<CastReversedEvent>();
        Assert.Null(new OfferDryRun(game.Context(game.Alice), game.Services.Effects).WhyNotCast(spell, null, null));
        Assert.True(await game.CastAsync(game.Alice, spell, target), string.Join("; ", reversed.Select(item => item.Reason)));
        Assert.Equal(1, game.Alice.ManaPool.Total);
        Assert.Equal(!food, foodToken.IsPresentOnBattlefield);
        Assert.All(cards, card => Assert.Equal(food ? ZoneType.Graveyard : ZoneType.Exile, card.Zone));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, target.Zone);
    }

    [Fact]
    public async Task ASecondCastCanForageInADifferentWay()
    {
        using var game = new TestGame();
        var player = game.Alice;
        var spell = game.Place(player, "Feed the Cycle", ZoneType.Hand);
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Bob, "Grizzly Bears");
        var food = Fx.CreateFood(player, game.Services.Zones);
        var cards = Enumerable.Range(0, 3).Select(_ => game.Place(player, "Forest", ZoneType.Graveyard)).ToArray();
        var context = game.Context(player);
        var definition = context.SpellDefinitions!(spell, player)!;
        var price = Assert.IsType<OneOfAdditionalCost>(Assert.Single(definition.AdditionalCostsOrEmpty));
        var forage = Assert.IsType<OneOfAdditionalCost>(Assert.Single(price.Options));
        var flow = new SpellCastFlow(game.Services.Stack, game.Services.Zones, game.Services.EventBus);
        var script = game.Script(player);

        game.AddMana(player, "{1}{B}");
        script.QueueChoice(items =>
            [items.OfType<CostOption>().Single(option => option.Label.StartsWith("exile ", StringComparison.Ordinal))]);
        await Cast(first);
        Assert.All(cards, card => Assert.Equal(ZoneType.Exile, card.Zone));
        await game.ResolveAsync();
        Assert.True(food.IsPresentOnBattlefield);
        game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand);
        game.AddMana(player, "{1}{B}");

        var firstPayment = Assert.IsAssignableFrom<IAdditionalCost>(forage.ChosenCost);
        Assert.Null(new OfferDryRun(context, game.Services.Effects).WhyNotCast(spell, null, null));
        Assert.Same(firstPayment, forage.ChosenCost);
        await Cast(second);
        Assert.False(food.IsPresentOnBattlefield);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, second.Zone);

        Task<StackSpell> Cast(ICard target)
        {
            script.QueueTargets([target]);
            return flow.CastAsync(player, spell, definition, script, context,
                payment: CastPayment.Asked(PaymentContext.For(player)));
        }
    }

    [Fact]
    public async Task BlightTwoPutsBothCountersOnTheSelectedCreature()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Wild Unraveling", ZoneType.Hand);
        var spared = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Hill Giant"));
        var chosen = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Grizzly Bears"));
        var other = game.Place(game.Bob, "Hill Giant", ZoneType.Hand);
        var target = game.PushSpell(game.Bob, other);
        game.AddMana(game.Alice, "{U}{U}");
        game.Script(game.Alice).QueueChoice(_ => [chosen]);

        var reversed = game.Record<CastReversedEvent>();
        Assert.Null(new OfferDryRun(game.Context(game.Alice), game.Services.Effects).WhyNotCast(spell, null, null));
        Assert.True(await game.CastAsync(game.Alice, spell, target), string.Join("; ", reversed.Select(item => item.Reason)));
        Assert.Equal(0, spared.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(2, chosen.Counters.Count(CounterType.MinusOneMinusOne));
        var receipt = Assert.Single(Assert.IsType<StackSpell>(game.Services.Stack.Top).PaidObjects);
        Assert.Equal(ObjectCostAction.Counter, receipt.Action);
        Assert.Equal(chosen.InstanceId, Assert.Single(receipt.Objects).Object.CardId);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, chosen.Zone);
        Assert.Equal(ZoneType.Graveyard, other.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public async Task PayingLifeIsAllowedAtExactlyThePrintedAmount(int life, bool canCast)
    {
        using var game = new TestGame(alice: new(Life: life), carol: new(), dave: new());
        var spell = game.Place(game.Alice, "Bitter Triumph", ZoneType.Hand);
        var target = game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "{1}{B}");

        Assert.Equal(canCast, await game.CastAsync(game.Alice, spell, target));
        Assert.Equal(canCast ? 0 : life, game.Alice.LifeTotal);
        if (canCast)
        {
            await game.ResolveAsync();
            Assert.False(game.Alice.IsInGame);
        }
    }

    [Theory]
    [InlineData(924, false)]
    [InlineData(925, true)]
    public async Task FourBotsFinishAGameWithChoicePrices(int seed, bool client)
    {
        string[] spells = ["Bitter Triumph", "Demand Answers", "Annihilating Glare"];
        var deck = Enumerable.Repeat("Swamp", 12).Concat(Enumerable.Repeat("Mountain", 12))
            .Concat(new[] { "Walking Corpse", "Child of Night", "Banehound", "Sengir Vampire", "Scathe Zombies", "Giant Scorpion" }
                .Concat(spells).SelectMany(card => Enumerable.Repeat(card, 4))).ToArray();
        var seat = new TestSeat(Deck: deck);
        using var game = new TestGame(seat, seat, seat, seed: seed, dave: seat);
        foreach (var player in game.Players)
            game.SetAgent(player, client ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: seed))
                : new HeuristicBotAgent());
        var casts = game.Record<SpellCastEvent>();
        var reversed = game.Record<CastReversedEvent>();

        var result = await game.PlayFromStartAsync(turns: 160).WaitAsync(HangGuard.Bound);

        Assert.NotNull(result.Winner);
        Assert.Contains(casts, cast => cast.Spell is StackSpell spell && spells.Contains(spell.Card.Name));
        Assert.Empty(reversed);
    }
}
