using System.Reflection;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Services;
using Majik.Core.Tests.Definitions.Cases;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Definitions;

[Trait("Category", "Guard")]
public sealed class CopiedFactoryDepartureTriggersGuardTests(ITestOutputHelper output)
{
    private sealed class UnclassifiedMove : ITriggerCondition
    {
        public Type EventType => typeof(CardMovedEvent);
        public bool Matches(GameEvent occurrence, ITriggeredAbility ability) => true;
    }

    [Fact]
    public void AZoneChangeWatcherMustDeclareItsTiming()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Forest");
        Assert.Throws<InvalidOperationException>(() => new EventTriggerCondition<CardMovedEvent>((_, _) => true));
        Assert.Throws<InvalidOperationException>(() => new TriggeredAbility(source, game.Alice, new UnclassifiedMove()));
    }

    // CR 113.6, 603.6c, 603.10a. Another nontoken creature of the watcher's owner dies.
    // Bridge explicitly functions in the graveyard. The other four function on the battlefield.
    [Theory]
    [InlineData("Aetherworks Marvel", 1, 0)]
    [InlineData("Blood Artist", 1, 0)]
    [InlineData("Zulaport Cutthroat", 1, 0)]
    [InlineData("Falkenrath Noble", 1, 0)]
    [InlineData("Bridge from Below", 0, 1)]
    public void WatchersOfOtherObjectsFunctionInTheirPrintedZone(string name, int battlefield, int graveyard)
    {
        using var game = new TestGame(carol: new TestSeat());
        var onField = game.Place(game.Carol, name);
        var inGrave = game.Place(game.Carol, name, ZoneType.Graveyard);
        var inHand = game.Place(game.Carol, name, ZoneType.Hand);
        var other = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Leave(other, ZoneType.Graveyard);
        fired.Count(f => ReferenceEquals(f.Ability.Source, onField)).Should().Be(battlefield);
        fired.Count(f => ReferenceEquals(f.Ability.Source, inGrave)).Should().Be(graveyard);
        fired.Count(f => ReferenceEquals(f.Ability.Source, inHand)).Should().Be(0);
    }

    [Theory]
    [InlineData(ZoneType.Graveyard, false)]
    [InlineData(ZoneType.Graveyard, true)]
    [InlineData(ZoneType.Exile, false)]
    [Trait("ReleaseCohortFiltered", "check")]
    public async Task AFactoryTokenCopyFiresTheExpectedTriggersForItsDeparture(ZoneType destination, bool sacrifice)
    {
        var rows = GeneratedCardInventory.RegisteredNames()
            .Select(EmbeddedCardRepository.Shared.GetByName)
            .OfType<CardEntity>().DistinctBy(row => row.Name).OrderBy(row => row.Name);

        var cases = DepartureCases.All;
        var scenario = sacrifice ? Departure.Sacrificed : destination == ZoneType.Exile ? Departure.Exile : Departure.Graveyard;
        var mismatches = new List<string>();
        var undeclared = 0;
        var covered = 0;
        var positive = 0;
        var filter = CardFilter.Current;
        foreach (var row in filter.Of(rows, row => row.Name))
        {
            using var game = new TestGame();
            game.Services.Effects.ActivePlayer = game.Alice;
            var faces = CopiedTriggersGuardTests.Faces(game, row);
            foreach (var (face, donor) in faces)
            {
                var oracle = row.Faces.Count == 0 ? row.OracleText : row.Faces.FirstOrDefault(f => f.Name == face)?.OracleText;
                DepartureExpectation expectation;
                try
                {
                    expectation = cases.For(face, oracle);
                }
                catch (InvalidOperationException error) when (filter.IsActive)
                {
                    mismatches.Add(error.Message);
                    continue;
                }
                var expected = expectation.Firings.For(scenario);
                var watchers = donor.Abilities.OfType<ITriggeredAbility>().Where(t =>
                    t.Condition.EventType == typeof(CardMovedEvent) || t.Condition.EventType == typeof(PermanentSacrificedEvent)).ToArray();
                if (expectation.WatcherProblem(face, scenario, watchers.Length > 0) is { } built)
                    mismatches.Add(built);

                // Keep the inventory independent of declarations. A declared positive also has to run
                // if its last watcher disappears.
                if (expected == 0 && !watchers.Any(t => sacrifice || t.Condition.EventType == typeof(CardMovedEvent))) continue;

                // CR 113.6, 603.6c. Check each factory's functional zone independently
                // of whether the particular departure below matches its condition.
                foreach (var watcher in watchers)
                {
                    var expectedZone = expectation.FunctionalZone(watcher.Condition.ZoneTiming);
                    if (!watcher.ActiveZones.SetEquals([expectedZone]))
                        mismatches.Add($"{face} / {scenario}: expected a {watcher.Condition.ZoneTiming} watcher only in {expectedZone}, got {string.Join(", ", watcher.ActiveZones)}");
                }

                // Give the printed control the same token characteristics and owner as the copy (CR 111.2).
                // Check both against the scenario's expectation, including zero.
                donor.IsToken = true;
                donor.ChangeOwner(game.Alice);
                if (expectation.GraveyardCard is { } card) game.Place(game.Alice, card, ZoneType.Graveyard);
                game.Place(game.Alice, donor);
                var (departure, printed) = await ReadDeparture(game, donor, destination, sacrifice);
                var copy = CopyFromDeparture(game, donor, departure);
                if (copy is null)
                {
                    if (expected != 0) mismatches.Add($"{face} / {scenario}: the copy could not enter (expected {expected} firings)");
                    if (printed != expected)
                        mismatches.Add($"{face} / {scenario}: expected {expected}, printed fired {printed} ({expectation.Declaration ?? "no departure case"})");
                    continue;
                }

                covered++;
                if (expected != 0) positive++;
                if (expectation.Declaration is null) undeclared++;
                var (_, actual) = await ReadDeparture(game, copy, destination, sacrifice);
                output.WriteLine($"{face}\t{scenario}\t{CardImplementation.IsPlayable(row, out _)}\t{expected}\t{printed}\t{actual}");
                if (expectation.FiringProblem(face, scenario, printed, actual) is { } firing)
                    mismatches.Add(firing);
            }
        }

        output.WriteLine($"{covered} factory faces entered, {positive} expected to fire, {undeclared} with no departure declaration.");
        if (!filter.IsActive)
        {
            positive.Should().BeGreaterThan(0);
            covered.Should().BeGreaterThan(positive, "this sweep also exercises zero-firing scenarios");
        }
        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }

    private static async Task<(CardMovedEvent Departure, int Firings)> ReadDeparture(TestGame game, Permanent card, ZoneType destination, bool sacrifice)
    {
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        var moved = game.Record<CardMovedEvent>();
        if (sacrifice)
            await game.Services.Zones.SacrificeAsync([card], ResolutionContext.For(game.Alice, null, game.Context(), chosenTargets: null));
        else game.Leave(card, destination);
        var firings = fired.Where(e => ReferenceEquals(e.Ability.Source, card))
            .Select(e => e.TriggeringEvent is PermanentSacrificedEvent sacrificed ? sacrificed.Move : e.TriggeringEvent)
            .OfType<CardMovedEvent>()
            .Count(e => ReferenceEquals(e.DepartedCard, card));
        return (moved.Single(e => ReferenceEquals(e.DepartedCard, card)), firings);
    }

    private static Permanent? CopyFromDeparture(TestGame game, Permanent donor, CardMovedEvent departure)
    {
        var bear = game.Place(game.Alice, "Grizzly Bears");
        var grave = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var relic = game.Place(game.Alice, "Prophetic Prism");
        var swamp = game.Place(game.Alice, "Swamp");
        var host = new object[] { bear, relic, grave, game.Alice, game.Bob, swamp }.FirstOrDefault(host => AuraEnchant.CanEnchant(donor, host));
        return TokenFactory.CreateCopies(donor, game.Alice, sourceObject: departure.ObjectThatLeft,
            auraEntry: AuraEntry.AttachedTo(host)).SingleOrDefault();
    }
}
