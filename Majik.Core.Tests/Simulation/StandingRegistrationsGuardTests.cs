using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #5822 — whole-pool guard: a copy of a game has the registrations of the game
/// it copies, and a card that enters or leaves the battlefield there makes and
/// undoes what the same move does in the game. Every implemented card, three
/// seats: one on Alice's battlefield, one in Bob's hand. A card that registers
/// in a new way is covered without being listed; a new per-game store fails
/// until it is carried or excluded with its item.
/// </summary>
[Trait("Category", "Guard")]
public sealed partial class StandingRegistrationsGuardTests(ITestOutputHelper output)
{
    /// <summary>What a copy does with each store a game holds. Exclusions only shrink.</summary>
    private static readonly Dictionary<string, string> Stores = new(StringComparer.Ordinal)
    {
        ["GameServices.Effects"] = "carried (StandingRegistrations)",
        ["GameServices.Replacements"] = "carried (StandingRegistrations)",
        ["GameServices.EventBus"] = "carried (StandingRegistrations): the typed handlers",
        ["GameServices.Triggers"] = "carried (StandingRegistrations)",
        ["GameServices.AttackRestrictions"] = "not carried: #5824",
        ["GameServices.Registries"] = "the stores below",
        ["GameServices.Stack"] = "copied by GameStateCloner",
        ["GameServices.TurnState"] = "copied by GameStateCloner",
        ["GameServices.Zones"] = "the copy's own service",
        ["GameServices.StateBasedActions"] = "the copy's own service",
        ["GameServices.Resolver"] = "the copy's own service",
        ["GameServices.Combat"] = "the copy's own service",
        ["GameServices.Priority"] = "the copy's own service",
        ["GameServices.Decisions"] = "the copy's own service",
        ["GameServices.Players"] = "the copy's own seats",
        ["GameServices.Cards"] = "read-only card data",
        ["GameServices.SpellProgramCards"] = "read-only card data",
        ["GameServices.LandDrops"] = "a turn tally, seeded by SandboxGame.From",
        ["GameServices.ExtraTurns"] = "queued turns, no card registration",
        ["GameServices.ControlPlayers"] = "controlled turns, no standing card registration",
        ["GameServices.Wiring"] = "the game's own handlers, never carried",
        ["GameRegistries.Agents"] = "wiring lookup",
        ["GameRegistries.Players"] = "wiring lookup",
        ["GameRegistries.Randoms"] = "wiring lookup",
        ["GameRegistries.EventBuses"] = "wiring lookup",
        ["GameRegistries.ZoneServices"] = "wiring lookup",
        ["GameRegistries.ContinuousEffects"] = "wiring lookup",
        ["GameRegistries.Triggers"] = "wiring lookup",
        ["GameRegistries.Casting"] = "copied by GameStateCloner",
        ["GameRegistries.UntapSteps"] = "not carried: #5824",
        ["GameRegistries.FlashGrants"] = "not carried: #5824",
        ["GameRegistries.IndestructibleGrants"] = "not carried: #5824",
        ["GameRegistries.SkipDraws"] = "not carried: #5824",
        ["GameRegistries.PlayerAbilities"] = "not carried: #5824",
        ["GameRegistries.ZonePlays"] = "not carried: #5824",
        ["GameRegistries.Activations"] = "not carried: #5824",
        ["GameRegistries.ControlPlayers"] = "not carried: #5824",
        ["GameRegistries.AttackRestrictions"] = "not carried: #5824",
        ["GameRegistries.AdditionalCombats"] = "not carried: #5824",
    };

    [Fact]
    public void EveryStoreAGameHolds_IsCarriedOrExcludedWithItsReason()
    {
        var held = new[] { typeof(GameServices), typeof(GameRegistries) }
            .SelectMany(type => type
                .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Select(property => $"{type.Name}.{property.Name}"));

        held.Should().BeEquivalentTo(Stores.Keys);
    }

    [Fact]
    public async Task EveryImplementedCard_HasTheSameRegistrationsInACopy()
    {
        var names = EmbeddedCardRepository.Shared.Search(null, implementedOnly: true, limit: int.MaxValue)
            .Where(card => card.IsImplemented).Select(card => card.Name)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        names.Should().HaveCountGreaterThan(2000);

        // #4469 — a reversible card's row ("Forest // Forest") builds a card that
        // cannot be copied at all. Remove with that item.
        var uncopyable = names.RemoveAll(IsReversibleRow);
        uncopyable.Should().BeGreaterThan(0, "drop the exclusion once #4469 is closed");

        var failures = new List<string>();
        foreach (var name in names)
        {
            try
            {
                await Check(name, failures);
            }
            catch (Exception e)
            {
                failures.Add($"{name}: {e.GetType().Name}: {e.Message.Split('\n')[0]}");
            }
        }

        output.WriteLine($"{names.Count} cards, {failures.Count} failures");
        foreach (var failure in failures) output.WriteLine(failure);
        failures.Should().BeEmpty();
    }

    private static bool IsReversibleRow(string name) =>
        name.Split(" // ") is [var front, var back] && front == back;

    private static async Task Check(string name, List<string> failures)
    {
        using var game = new TestGame(carol: new());
        var held = game.Place(game.Bob, name, ZoneType.Hand);
        var standing = held is Permanent ? game.Place(game.Alice, name) : null;
        var live = RegistrationInventory.Of(game.Services);

        List<string> copied, entered, left;
        int copiedEntries, copiedEnteredEntries;
        using (var copy = new GameCopy(game))
        {
            copied = [.. RegistrationInventory.Of(copy.Services)];
            Compare(name, "copied", live, copied, failures);
            copiedEntries = standing is null ? 0 : copy.Of(standing).ActiveBattlefieldRegistrations;

            // An optional "enter as a copy" is declined: taken, a clone copying the same
            // clone is offered the choice again without end.
            copy.Script(game.Bob).QueueFromPile((ICard?)null);
            copy.Script(game.Bob).QueueYesNo(false); // a shock land enters tapped
            if (held is Permanent) await copy.MoveAsync(copy.Of(held), ZoneType.Battlefield);
            entered = [.. RegistrationInventory.Of(copy.Services)];
            copiedEnteredEntries = copy.Of(held).ActiveBattlefieldRegistrations;
            if (standing is not null)
            {
                await copy.MoveAsync(copy.Of(held), ZoneType.Graveyard);
                await copy.MoveAsync(copy.Of(standing), ZoneType.Graveyard);
            }
            left = [.. RegistrationInventory.Of(copy.Services)];
        }

        // Nothing done in the copy reaches the game.
        Compare(name, "game after the copy's moves", live, RegistrationInventory.Of(game.Services), failures);
        if (standing is null) return;
        if (standing.ActiveBattlefieldRegistrations != copiedEntries)
            failures.Add($"{name}: {copiedEntries} battlefield registrations in the copy, "
                + $"{standing.ActiveBattlefieldRegistrations} in the game");

        game.Script(game.Bob).QueueFromPile((ICard?)null);
        game.Script(game.Bob).QueueYesNo(false);
        await Move(game, held, ZoneType.Battlefield);
        var liveEntered = RegistrationInventory.Of(game.Services);
        if (held.ActiveBattlefieldRegistrations != copiedEnteredEntries)
            failures.Add($"{name}: entering made {copiedEnteredEntries} battlefield registrations in the copy, "
                + $"{held.ActiveBattlefieldRegistrations} in the game");
        Compare(name, "entering added", Added(live, liveEntered), Added(copied, entered), failures);
        Compare(name, "entering removed", Added(liveEntered, live), Added(entered, copied), failures);

        await Move(game, held, ZoneType.Graveyard);
        await Move(game, standing, ZoneType.Graveyard);
        var liveLeft = RegistrationInventory.Of(game.Services);
        Compare(name, "leaving added", Added(liveEntered, liveLeft), Added(entered, left), failures);
        Compare(name, "leaving removed", Added(liveLeft, liveEntered), Added(left, entered), failures);
    }

    private static async Task Move(TestGame game, Card card, ZoneType to)
    {
        using var scope = game.Game.EnterScope();
        var player = card.Controller ?? card.Owner!;
        await game.Services.Zones.MoveCardAsync(card, card.Zone, to,
            new Majik.Core.Abilities.ResolutionContext(player, null, game.Context(player),
                Array.Empty<IReadOnlyList<object>>()),
            player);
    }

    /// <summary>The lines of <paramref name="after"/> not in <paramref name="before"/>, timestamps aside
    /// (a new effect's stamp is its own game's).</summary>
    private static List<string> Added(IEnumerable<string> before, IEnumerable<string> after)
    {
        var left = before.Select(line => Stamp().Replace(line, "")).ToList();
        return after.Select(line => Stamp().Replace(line, "")).Where(line => !left.Remove(line)).ToList();
    }

    private static void Compare(string name, string what, IEnumerable<string> expected, IEnumerable<string> actual,
        List<string> failures)
    {
        var want = expected.Order(StringComparer.Ordinal).ToList();
        var have = actual.Order(StringComparer.Ordinal).ToList();
        if (want.SequenceEqual(have, StringComparer.Ordinal)) return;
        var missing = want.ToList();
        var extra = have.Where(line => !missing.Remove(line)).ToList();
        failures.Add($"{name}: {what}: missing [{string.Join("; ", missing)}] extra [{string.Join("; ", extra)}]");
    }

    [GeneratedRegex(" @\\d+$")]
    private static partial Regex Stamp();
}
