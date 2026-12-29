using System.Collections.Immutable;
using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[CatalogOwner(typeof(BloodthirstKeywordFamily), "family:bloodthirst", "row:7dc916ef52a0", "row:b13f9b2184cd")]
[PlaysFamily("bloodthirst")]
public sealed class BloodthirstLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = ImmutableDictionary<string, string>.Empty;
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        Plays(name, Bearers().Single(entry => entry.Card == name).Parameter, Variant.Plain));

    // Derive the game expectations from the printed token, independently of the family reader.
    internal static IEnumerable<(string Card, string Parameter)> Bearers() =>
        from entry in FamilyCards.PoolLines()
        from line in entry.Lines
        where line.RecordText.StartsWith("Bloodthirst ", StringComparison.Ordinal)
        select (entry.Card.Name, line.RecordText["Bloodthirst ".Length..]);

    public static TheoryData<string, string> Printing()
    {
        var cases = new TheoryData<string, string>();
        foreach (var (card, parameter) in Bearers()) cases.Add(card, parameter);
        return cases;
    }

    [Theory]
    [MemberData(nameof(Printing))]
    public Task EveryBearerEntersWithItsPrintedAmount(string name, string parameter) =>
        Plays(name, parameter, Variant.Plain);

    internal static async Task Plays(string name, string parameter, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var (owner, controller) = (table.Owner, table.You);
        var source = game.Place(controller, "Grizzly Bears");
        var opponent = variant == Variant.ThreeSeats ? game.Bob : table.Foe;
        var card = (Permanent)game.Place(owner, name, ZoneType.Library);

        if (variant == Variant.Copy)
        {
            await Enter(game, card, owner);
            CountersService.Add(card, CounterType.PlusOnePlusOne, 9);
            Deal(game, source, owner, 2, combat: true);
            Deal(game, source, owner, 3);
            var copy = TokenFactory.CreateCopies(card, controller).Single();
            EntryCountersOn(copy).Should().Be(Expected(parameter, 5), "a copy enters for its own controller (CR 707.2, 702.54)");
            EntryCountersOn(card).Should().Be(9);
            return;
        }

        await Enter(game, card, controller);
        EntryCountersOn(card).Should().Be(0, "no damage has been dealt yet (CR 702.54)");
        var undamaged = card;
        card = (Permanent)game.Place(owner, name, ZoneType.Library);
        Deal(game, source, controller, 7);
        await Enter(game, card, controller);
        EntryCountersOn(card).Should().Be(0, "damage to the incoming controller never qualifies (CR 614.12, 702.54)");
        card = (Permanent)game.Place(owner, name, ZoneType.Library);
        Deal(game, source, opponent, 2, combat: true);
        await Enter(game, card, controller);
        EntryCountersOn(card).Should().Be(Expected(parameter, 2), "combat damage alone qualifies (CR 702.54)");
        card = (Permanent)game.Place(owner, name, ZoneType.Library);
        Deal(game, source, opponent, 3);
        await Enter(game, card, controller);
        card.Controller.Should().BeSameAs(controller);
        EntryCountersOn(card).Should().Be(Expected(parameter, 5), $"{name} enters for {controller.Name} (CR 614.12, 702.54)");

        if (variant == Variant.ThreeSeats)
        {
            Deal(game, source, table.Foe, 4);
            card = (Permanent)game.Place(owner, name, ZoneType.Library);
            await Enter(game, card, controller);
            EntryCountersOn(card).Should().Be(Expected(parameter, 9), "X totals damage across opponents (CR 702.54b)");
        }
        EntryCountersOn(undamaged).Should().Be(0, "damage after entry never changes the counters (CR 614.1c)");
    }

    internal static int Expected(string parameter, int damage) => damage == 0 ? 0
        : parameter == "X" ? damage : int.Parse(parameter, CultureInfo.InvariantCulture);

    internal static int EntryCountersOn(ICard card) => ((Permanent)card).Counters.Count(CounterType.PlusOnePlusOne);

    internal static void Deal(TestGame game, Card source, Player victim, int amount, bool combat = false) =>
        DamageFunnel.Deal(victim, amount, source, combat, game.Services.Replacements, events: game.Services.EventBus)
            .Should().Be(amount);

    internal static async Task Enter(TestGame game, Permanent card, Player controller, int otherCounters = 0)
    {
        var context = ResolutionContext.For(controller, null, game.Context(), null);
        await game.Services.Zones.MoveCardAsync(card, card.Zone, ZoneType.Battlefield, context, controller,
            entersWith: otherCounters == 0 ? null : (CounterType.PlusOnePlusOne, otherCounters));
        card.Zone.Should().Be(ZoneType.Battlefield);
    }
}
