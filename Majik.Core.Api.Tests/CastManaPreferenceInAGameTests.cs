using System.Reflection;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

[OwnCardRows("These games cover shared payment preferences on the boards that exposed them.")]
public sealed class CastManaPreferenceInAGameTests
{
    [Theory]
    [InlineData(0, "", 0, 0)]
    [InlineData(1, "", 1, 1)]
    [InlineData(2, "", 2, 2)]
    [InlineData(3, "RR", 3, 2)]
    [InlineData(5, "", 5, 5)]
    public async Task ExplosivesUsesTheMostColorsForItsAnnouncedX(int x, string floating, int charges, int taps)
    {
        var board = x switch
        {
            3 => "Forest,Island",
            5 => "Mountain,Mountain,Forest,Island,Plains,Swamp",
            _ => "Mountain,Mountain,Forest",
        };
        foreach (var seat in Enum.GetValues<Payer>())
        {
            using var game = new TestGame();
            var lands = PutLands(game, board);
            game.SetTurn(game.Alice);
            if (floating.Length > 0) game.AddMana(game.Alice, floating);
            var explosives = (Permanent)game.Place(game.Alice, "Engineered Explosives", ZoneType.Hand);
            if (seat == Payer.Automatic) game.Script(game.Alice).QueueX(x);
            else game.SetAgent(game.Alice, AnnounceXThenAskBot.Wrap(Bot(game, seat), x));

            (await game.CastAsync(game.Alice, explosives)).Should().BeTrue();
            await game.ResolveAsync();

            explosives.Counters.Count(CounterType.Charge).Should().Be(charges, "{0} pays for X = {1}", seat, x);
            lands.Count(land => land.IsTapped).Should().Be(taps);
        }
    }

    [Theory]
    [InlineData("Swamp,Swamp,Swamp,Forest,Island")]
    [InlineData("Forest,Island,Swamp,Swamp,Swamp")]
    [InlineData("Swamp,Overgrown Tomb,Watery Grave")]
    [InlineData("Swamp,Swamp,Swamp,Overgrown Tomb,Watery Grave")]
    public async Task PainfulTruthsSpendsThreeColors(string lands)
    {
        foreach (var seat in Enum.GetValues<Payer>())
        {
            using var game = StartGame(seat, lands);
            var truths = game.Place(game.Alice, "Painful Truths", ZoneType.Hand);

            await Cast(game, seat, truths);
            await game.ResolveAsync();

            game.Alice.LifeTotal.Should().Be(17, "{0} uses all three colors", seat);
        }
    }

    [Theory]
    [InlineData("Tajuru Stalwart", "Forest,Forest,Forest,Island,Plains", 3)]
    [InlineData("Glinting Creeper", "Forest,Forest,Forest,Forest,Forest,Island,Swamp", 6)]
    public async Task BothBotsAndAutomaticPaymentGiveConvergeCreaturesTheirCounters(string name, string lands, int count)
    {
        foreach (var seat in Enum.GetValues<Payer>())
        {
            using var game = StartGame(seat, lands);
            var creature = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);

            await Cast(game, seat, creature);
            await game.ResolveAsync();

            creature.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(count, "{0} spends three colors", seat);
        }
    }

    [Theory]
    [InlineData("Thalia, Guardian of Thraben", "Swamp,Swamp,Forest,Island", 3)]
    [InlineData("Jet Medallion", "Swamp,Forest", 2)]
    public async Task TheLockedCostIncludesTaxesAndReductions(string modifier, string board, int draws)
    {
        using var game = new TestGame(alice: new(Deck: DrawPile()));
        var lands = PutLands(game, board);
        game.Place(modifier.StartsWith("Thalia", StringComparison.Ordinal) ? game.Bob : game.Alice, modifier);
        game.SetTurn(game.Alice);
        var truths = game.Place(game.Alice, "Painful Truths", ZoneType.Hand);

        await Cast(game, Payer.Automatic, truths);
        await game.ResolveAsync();

        lands.Should().OnlyContain(land => land.IsTapped);
        game.Alice.LifeTotal.Should().Be(20 - draws);
    }

    // CR 601.2f-h, 702.85a: cascade casts the spell without its mana cost, and the mana of the two taxes is spent on it.
    [Fact]
    public async Task ASpellCastByCascadeCountsTheColorsOfItsTaxes()
    {
        foreach (var seat in Enum.GetValues<Payer>())
        {
            using var game = StartGame(seat, "Swamp,Swamp,Forest");
            foreach (var player in game.Players) game.Place(player, "Thalia, Guardian of Thraben");
            var truths = game.Place(game.Alice, "Painful Truths", ZoneType.Library);
            game.Alice.Zones.Library.RemoveCard(truths);
            game.Alice.Zones.Library.InsertCardAt(0, truths);
            var elf = game.Place(game.Alice, "Bloodbraid Elf", ZoneType.Hand);
            game.AddMana(game.Alice, "2RG");
            if (seat == Payer.Automatic) game.Script(game.Alice).QueueYesNo(true);

            (await game.CastAsync(game.Alice, elf)).Should().BeTrue();
            await game.ResolveAsync();

            truths.Zone.Should().Be(ZoneType.Graveyard, "{0} casts it", seat);
            game.Alice.Zones.Battlefield.GetCards().Count(card => card is Permanent { IsTapped: true }).Should().Be(2);
            game.Alice.LifeTotal.Should().Be(18, "{0} pays the taxes with two colors", seat);
        }
    }

    [Theory]
    [InlineData("Ardenvale Paladin", "Island,Island,Plains,Plains,Plains", 1)]
    [InlineData("Henge Walker", "Forest,Island,Swamp,Swamp,Swamp", 1)]
    [InlineData("Steel Exemplar", "Forest,Island,Swamp,Swamp,Swamp,Swamp,Swamp", 2)]
    public async Task AThresholdRewardsOnlyWhatItsConditionCounts(string name, string lands, int count)
    {
        using var game = StartGame(Payer.Automatic, lands);
        var creature = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);

        await Cast(game, Payer.Automatic, creature);
        await game.ResolveAsync();

        creature.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(count);
    }

    [Theory]
    [InlineData(3, 8)]
    [InlineData(20, 3)]
    [InlineData(20, 2)]
    public async Task BotsDrawWithTheColorsTheyCanSpare(int life, int library)
    {
        foreach (var seat in new[] { Payer.EngineBot, Payer.ClientBot })
        {
            using var game = StartGame(seat, "Swamp,Swamp,Swamp,Forest,Island", life, library);
            var draws = game.Record<CardDrawnEvent>();
            var truths = game.Place(game.Alice, "Painful Truths", ZoneType.Hand);

            await Cast(game, seat, truths);
            await game.ResolveAsync();

            var count = Math.Min(2, library - 1);
            draws.Should().HaveCount(count);
            game.Alice.LifeTotal.Should().Be(life - count);
        }
    }

    // CR 601.2h, 202.2: the exile compares the target's mana value with the colors spent.
    [Fact]
    public async Task PrismaticEndingSpendsEnoughColorsForItsTarget()
    {
        foreach (var seat in Enum.GetValues<Payer>())
        {
            using var game = new TestGame();
            PutLands(game, "Plains,Plains,Plains,Island,Swamp");
            game.SetTurn(game.Alice);
            var target = game.Place(game.Bob, "Centaur Courser");
            var ending = game.Place(game.Alice, "Prismatic Ending", ZoneType.Hand);
            if (seat == Payer.Automatic) game.Script(game.Alice).QueueX(2);
            else game.SetAgent(game.Alice, AnnounceXThenAskBot.Wrap(Bot(game, seat), 2));

            (await game.CastAsync(game.Alice, ending, target)).Should().BeTrue();
            await game.ResolveAsync();

            target.Zone.Should().Be(ZoneType.Exile, "{0} spends three colors", seat);
        }
    }

    [Fact]
    public async Task BringToLightFindsACardForFiveColors()
    {
        using var game = new TestGame(alice: new(Deck: [.. Enumerable.Repeat("Air Elemental", 4)]));
        PutLands(game, "Forest,Forest,Forest,Island,Plains,Swamp,Mountain");
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, "Bring to Light", ZoneType.Hand);

        await Cast(game, Payer.Automatic, spell);
        await game.ResolveAsync();

        game.Alice.Zones.Exile.GetCards().Should().ContainSingle(card => card.Name == "Air Elemental");
    }

    // CR 601.2h, 603.4: each "if {R}{R} was spent" is a condition of its own. One payment can meet both.
    [Theory]
    [InlineData("Vibrance", "Mountain,Mountain,Mountain,Mountain,Forest,Forest", ManaColor.Red, 2, ManaColor.Green, 2)]
    [InlineData("Vibrance", "Swamp,Swamp,Swamp,Forest,Mountain,Mountain,Forest", ManaColor.Red, 2, ManaColor.Green, 2)]
    [InlineData("Vibrance", "Swamp,Swamp,Swamp,Mountain,Forest,Forest", ManaColor.Red, 0, ManaColor.Green, 2)]
    [InlineData("Wistfulness", "Forest,Forest,Forest,Forest,Forest,Island,Island", ManaColor.Blue, 2, ManaColor.Green, 2)]
    public async Task ASpellWithTwoColorConditionsMeetsAsManyAsItsLandsAllow(
        string name, string lands, ManaColor first, int firstSpent, ManaColor second, int secondSpent)
    {
        foreach (var seat in Enum.GetValues<Payer>())
        {
            using var game = StartGame(seat, lands);
            var creature = game.Place(game.Alice, name, ZoneType.Hand);

            (await game.CastAsync(game.Alice, creature)).Should().BeTrue();

            creature.ManaSpent.Total.Should().Be(5);
            creature.ManaSpent.OfColor(first).Should().BeGreaterThanOrEqualTo(firstSpent, "{0} pays", seat);
            creature.ManaSpent.OfColor(second).Should().BeGreaterThanOrEqualTo(secondSpent, "{0} pays", seat);
        }
    }

    // With exactly the mana it needs floating, nothing is left to choose and nobody is asked.
    [Fact]
    public async Task ExactFloatingManaPaysWithoutAPrompt()
    {
        using var game = StartGame(Payer.Automatic, "Forest,Island");
        game.AddMana(game.Alice, "WU");
        var explosives = (Permanent)game.Place(game.Alice, "Engineered Explosives", ZoneType.Hand);
        game.Script(game.Alice).QueueX(2);
        var asked = false;
        game.Script(game.Alice).QueueMana(_ =>
        {
            asked = true;
            return PaymentAnswer.Proposed;
        });

        await Cast(game, Payer.Automatic, explosives);
        await game.ResolveAsync();

        asked.Should().BeFalse();
        explosives.Counters.Count(CounterType.Charge).Should().Be(2);
    }

    [Fact]
    public void TheBestCountIsOpenWhenFloatingManaPaysAndALandCouldCountMore()
    {
        using var game = StartGame(Payer.Automatic, "Forest,Island");
        game.AddMana(game.Alice, "RRR");
        var prism = game.Place(game.Alice, "Pentad Prism", ZoneType.Hand);

        var request = new PaymentRequest(TotalCost.ForCast(prism, game.Alice, game.Players), PaymentContext.For(game.Alice), prism);

        request.Preference.Should().Be(new PaymentPreferenceView(PaymentMeasure.Colors, null, null, null, 1, null));
    }

    // CR 106.3: Rain of Riches asks for Treasure mana only while there is some.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOrdinarySpellAsksForTreasureManaOnlyWithATreasure(bool treasure)
    {
        using var game = StartGame(Payer.Automatic, "Forest,Forest");
        game.Place(game.Alice, "Rain of Riches");
        if (treasure) Majik.Core.Tokens.TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        var bear = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);

        var wish = PaymentPreference.For(TotalCost.ForCast(bear, game.Alice, game.Players), PaymentContext.For(game.Alice));

        (wish is not null).Should().Be(treasure);
    }

    [Fact]
    public async Task AFreeProposalDoesNotTakeDamageForASpareColor()
    {
        using var game = StartGame(Payer.Automatic, "Wastes,Karplusan Forest");
        var explosives = (Permanent)game.Place(game.Alice, "Engineered Explosives", ZoneType.Hand);
        game.Script(game.Alice).QueueX(2);

        await Cast(game, Payer.Automatic, explosives);
        await game.ResolveAsync();

        explosives.Counters.Count(CounterType.Charge).Should().Be(0);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task TheProposalKeepsTheOldChoiceWhenItAlreadyPaysTheBestColors()
    {
        using var game = StartGame(Payer.Automatic, "Swamp,Forest,Island,Mountain");
        var truths = game.Place(game.Alice, "Painful Truths", ZoneType.Hand);
        var mountain = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(land => land.Name == "Mountain");

        await Cast(game, Payer.Automatic, truths);
        await game.ResolveAsync();

        mountain.IsTapped.Should().BeFalse();
        game.Alice.LifeTotal.Should().Be(17);
    }

    [Theory]
    [InlineData("Painful Truths", 3)]
    [InlineData("Grizzly Bears", null)]
    public async Task TheFacadeSendsTheMeasureOnlyForASpellThatReadsItsPayment(string name, int? count)
    {
        var table = LiveTable.Create(new Seat(Hand: [name], Battlefield: ["Swamp", "Swamp", "Forest", "Island"]), new Seat());
        var card = table.In(table.Alice, ZoneType.Hand, name);
        ManaPaymentViewDto? prompt = null;
        table.ManaAnswer = p =>
        {
            if (p.PlayerId != table.Alice.Id) return null;
            prompt = p.ManaPayment;
            return new ChooseManaCommand([]);
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(card)));

        table.Problems.Should().BeEmpty();
        prompt.Should().NotBeNull();
        prompt!.Preference.Should().Be(count is { } n ? new PaymentPreferenceDto("Colors", null, null, null, n, n) : null);
    }

    [Fact]
    public async Task AnAnyColorAbilityCanSupplyTheMissingColor()
    {
        using var game = StartGame(Payer.Automatic, "Mountain,Mountain,Forest");
        var bird = (Permanent)game.Place(game.Alice, "Birds of Paradise");
        bird.ClearSummoningSickness();
        var explosives = (Permanent)game.Place(game.Alice, "Engineered Explosives", ZoneType.Hand);
        game.Script(game.Alice).QueueX(3);

        await Cast(game, Payer.Automatic, explosives);
        await game.ResolveAsync();

        bird.IsTapped.Should().BeTrue();
        explosives.Counters.Count(CounterType.Charge).Should().Be(3);
    }

    [Fact]
    public async Task AutomaticPaymentUsesFloatingTreasureManaForItsFirstCascade()
    {
        using var game = StartGame(Payer.Automatic, "Forest,Forest");
        game.Place(game.Alice, "Rain of Riches");
        var bear = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "GG");
        await RainOfRichesInAGameTests.FloatTreasureAsync(game, game.Alice, ManaColor.Green);
        PaymentPreferenceView? view = null;
        game.Script(game.Alice).QueueMana(request =>
        {
            view = request.Preference;
            return PaymentAnswer.Proposed;
        });

        await Cast(game, Payer.Automatic, bear);

        RainOfRichesInAGameTests.Cascades(game).Should().ContainSingle();
        view.Should().Be(
            new PaymentPreferenceView(PaymentMeasure.Treasure, null, 1, null, 1, 1));
    }

    private enum Payer { Automatic, EngineBot, ClientBot }

    private static TestGame StartGame(Payer seat, string lands, int life = 20, int library = 8)
    {
        var game = new TestGame(alice: new(Deck: DrawPile(library), Life: life));
        PutLands(game, lands);
        game.SetTurn(game.Alice);
        if (seat != Payer.Automatic) game.SetAgent(game.Alice, Bot(game, seat));
        return game;
    }

    private static IPlayerAgent Bot(TestGame game, Payer seat) => seat == Payer.EngineBot ? new HeuristicBotAgent()
        : new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1));

    public class AnnounceXThenAskBot : DispatchProxy
    {
        private IPlayerAgent _bot = null!;
        private int _x;

        internal static IPlayerAgent Wrap(IPlayerAgent bot, int x)
        {
            var proxy = SeatProxies.Over<AnnounceXThenAskBot>(bot);
            var wrapper = (AnnounceXThenAskBot)(object)proxy;
            wrapper._bot = bot;
            wrapper._x = x;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name switch
        {
            nameof(IPlayerAgent.ChooseXAsync) => Task.FromResult(_x),
            nameof(IPlayerAgent.ChoosePriorityActionAsync) => Task.FromResult(PriorityAction.Pass),
            _ => method.Invoke(_bot, args),
        };
    }

    private static string[] DrawPile(int count = 8) => [.. Enumerable.Repeat("Forest", count)];

    private static Permanent[] PutLands(TestGame game, string lands)
    {
        var placed = lands.Split(',').Select(name => (Permanent)game.Place(game.Alice, name)).ToArray();
        foreach (var land in placed)
            if (land.IsTapped) land.Untap();
        return placed;
    }

    private static async Task Cast(TestGame game, Payer seat, ICard card)
    {
        if (seat == Payer.Automatic)
        {
            (await game.CastAsync(game.Alice, card)).Should().BeTrue();
            return;
        }
        using var scope = game.Game.EnterScope();
        var agent = AgentRegistry.Get(game.Alice)!;
        var action = await agent.ChoosePriorityActionAsync(game.Context(game.Alice));
        action.Should().BeOfType<PriorityAction.CastSpell>().Which.Card.Should().BeSameAs(card, "{0} casts the spell", seat);
        (await game.ActAsync(game.Alice, action)).Should().BeTrue();
    }
}
