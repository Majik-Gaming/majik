using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #6099, CR 400.2, 603.6, 614.1c–d, 614.12, 708.2a — whole-pool guard: a copy of the game made for one seat
/// leaves out what a card hidden from that seat registered, so every registration made as a card is built
/// says whose it is. Every implemented card, three seats, built into a library as a deck card is: each new
/// replacement, suppressor, continuous effect, triggered ability and event handler names that card, or is a
/// rule of the game that a card only introduces (finality counters, CR 122.1h); and the build adds nothing
/// to a rule store (CR 611.3a: those are the battlefield's). No allow-list: a card that registers in a new
/// way is covered without being listed, and every failing name is reported at once.
/// </summary>
[Trait("Category", "Guard")]
public sealed class BuildOriginGuardTests(ITestOutputHelper output)
{
    internal static List<string> PoolNames() =>
        [.. EmbeddedCardRepository.Shared.Search(null, implementedOnly: true, limit: int.MaxValue)
            .Where(card => card.IsImplemented).Select(card => card.Name)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    [Fact]
    public void EveryRegistrationAnImplementedCardsBuildMakes_NamesThatCardOrIsTheGames()
    {
        var names = PoolNames();
        names.Should().HaveCountGreaterThan(2000);

        var failures = new List<string>();
        var notBuilt = new List<string>();
        var checkedCards = 0;
        var made = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            try
            {
                Check(name, failures, made);
                checkedCards++;
            }
            catch (Exception e)
            {
                notBuilt.Add($"{name}: {e.GetType().Name}: {e.Message.Split('\n')[0]}");
            }
        }

        output.WriteLine($"{checkedCards} cards built, {failures.Count} failures, {notBuilt.Count} not built");
        foreach (var (kind, count) in made.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            output.WriteLine($"registered as the card is built: {kind} {count}");
        foreach (var line in notBuilt) output.WriteLine("not built: " + line);
        foreach (var failure in failures) output.WriteLine(failure);
        notBuilt.Should().BeEmpty("every implemented card can be built here, or the guard does not cover it");
        failures.Should().BeEmpty();
    }

    private static void Check(string name, List<string> failures, Dictionary<string, int> made)
    {
        using var game = new TestGame(carol: new());
        var services = game.Services;
        var replacements = services.Replacements;
        var bus = (EventBus)services.EventBus;

        // Measured before the card is built, not after.
        var replacementsBefore = replacements.All.ToHashSet(ReferenceEqualityComparer.Instance);
        var suppressorsBefore = replacements.Suppressors.ToHashSet(ReferenceEqualityComparer.Instance);
        var effectsBefore = services.Effects.RegisteredEffects.ToHashSet(ReferenceEqualityComparer.Instance);
        var triggersBefore = services.Triggers.Registered.ToHashSet(ReferenceEqualityComparer.Instance);
        var handlersBefore = bus.TypedHandlers().Select(h => (object)h.Handler).ToHashSet(ReferenceEqualityComparer.Instance);
        var handlerCountBefore = bus.HandlerCount;
        var rulesBefore = Rules(services);

        var card = (Card)game.Game.CreateCard(game.Alice, name);
        game.Game.Place(game.Alice, card, ZoneType.Library);

        void Note(string kind) => made[kind] = made.GetValueOrDefault(kind) + 1;
        string Of(Card? whose) => whose is null ? "no card" : ReferenceEquals(whose, card) ? "this card" : $"another card ({whose.Name})";

        var replacementKinds = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var replacement in replacements.All.Where(r => !replacementsBefore.Contains(r) && !services.Wiring.Contains(r)))
        {
            if (replacements.IsOfTheGame(replacement)) { replacementKinds.Add("the game's"); continue; }
            var whose = replacements.MadeFor(replacement);
            if (ReferenceEquals(whose, card)) { replacementKinds.Add("replacement"); continue; }
            failures.Add($"{name}: replacement {replacement.GetType().Name} is {Of(whose)}'s");
        }
        foreach (var kind in replacementKinds) Note(kind);

        foreach (var suppressor in replacements.Suppressors.Where(s => !suppressorsBefore.Contains(s)))
            failures.Add($"{name}: suppressor {suppressor.GetType().Name} registered as the card is built, which no record names");

        var handlers = bus.HandlersMadeFor().Where(h => !handlersBefore.Contains(h.Handler)
            && !services.Wiring.Contains(h.Handler)).ToList();
        if (handlers.Count > 0) Note("event handler");
        foreach (var (eventType, handler, whose) in handlers)
            if (!ReferenceEquals(whose, card))
                failures.Add($"{name}: handler for {eventType.Name} ({handler.Method.DeclaringType?.Name}.{handler.Method.Name}) is {Of(whose)}'s");
        var typedAfter = bus.TypedHandlers().Count(h => !handlersBefore.Contains(h.Handler));
        if (bus.HandlerCount - handlerCountBefore != typedAfter)
            failures.Add($"{name}: {bus.HandlerCount - handlerCountBefore - typedAfter} handler(s) of every event or an observer are subscribed as the card is built");

        foreach (var effect in services.Effects.RegisteredEffects.Where(e => !effectsBefore.Contains(e)))
        {
            Note("continuous effect");
            if (!ReferenceEquals(effect.OriginObject, card))
                failures.Add($"{name}: continuous effect {effect.GetType().Name} is {Of(effect.OriginObject as Card)}'s");
        }

        foreach (var ability in services.Triggers.Registered.Where(a => !triggersBefore.Contains(a)))
        {
            if (!ReferenceEquals(ability.Source, card))
                failures.Add($"{name}: triggered ability {ability.GetType().Name} is {Of(ability.Source as Card)}'s");
        }

        var rulesAfter = Rules(services);
        if (!rulesBefore.SequenceEqual(rulesAfter, StringComparer.Ordinal))
            failures.Add($"{name}: a build adds to a rule store: [{string.Join("; ", rulesAfter.Except(rulesBefore))}]");
    }

    /// <summary>The stores a card's printed rules go into while it is on the battlefield, and nothing else.</summary>
    private static List<string> Rules(GameServices services) =>
        [
            $"pending triggers {services.Triggers.PendingCount}, extra turns {services.ExtraTurns.Pending}",
            $"trigger suppressions {services.Triggers.SourceSuppressionCount} {services.Triggers.CreatureEtbTriggerSuppressionCount}",
            .. RegistrationInventory.Registries(services).Concat(RegistrationInventory.TurnFacts(services)).Order(StringComparer.Ordinal)
        ];
}
