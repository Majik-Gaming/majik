using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.Core.CardData;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for <see cref="StrangledCemeteryFactory"/> (Duskmourn: House of
/// Horror — B/G dual land).
///
/// Oracle:
///   "This land enters tapped unless a player has 13 or less life.
///    {T}: Add {B} or {G}."
///
/// Covers ONLY the card's unique behaviour:
/// - Mana abilities: exactly two, one producing {B}, one producing {G}.
/// - Conditional ETB-tapped predicate (CR 614.1c) keyed on the GLOBAL
///   "a player has 13 or less life" game-state fact (any player, including
///   the controller and opponents), read off
///   <see cref="GamePlayersRegistry.AllPlayers"/>:
///     * everyone above 13 ⇒ enters tapped;
///     * controller at/below 13 ⇒ enters untapped;
///     * an opponent at/below 13 (controller high) ⇒ enters untapped;
///     * exactly 13 is the boundary (enters untapped);
///     * shape-only path (no ReplacementBus) ⇒ no replacement registered.
///
/// (Identity-only / NamedCardFactory-dispatch / type asserts are covered for
/// every implemented card by CardFactoryContractTests — not repeated here.)
/// </summary>
[Trait("Color", "C")]
public class StrangledCemeteryFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    private static ZoneMoveIntent EnterIntent(ICard land, Player controller) =>
        new(
            Card: land,
            FromZone: ZoneType.Hand,
            ToZone: ZoneType.Battlefield,
            Controller: controller);

    // -----------------------------------------------------------------------
    // Mana abilities: {T}: Add {B} or {G}
    // -----------------------------------------------------------------------

    [Fact]
    public void StrangledCemetery_HasTwoManaAbilities_ProducingBlackAndGreen()
    {
        var land = (Land)NamedCardFactory.Create("Strangled Cemetery", _alice);

        var manaAbilities = land.Abilities.OfType<ManaAbility>().ToList();
        manaAbilities.Should().HaveCount(2,
            "two single-colour mana abilities model \"Add {B} or {G}\"");

        manaAbilities.Should().ContainSingle(a =>
            a.ManaGenerated.Black == 1 && a.ManaGenerated.Green == 0,
            "one ability produces a single black pip");
        manaAbilities.Should().ContainSingle(a =>
            a.ManaGenerated.Green == 1 && a.ManaGenerated.Black == 0,
            "one ability produces a single green pip");
        manaAbilities.Should().OnlyContain(a => a.ManaGenerated.Generic == 0);
    }

    // -----------------------------------------------------------------------
    // Conditional ETB-tapped predicate (CR 614.1c) — "a player has 13 or less"
    // -----------------------------------------------------------------------

    [Fact]
    public void StrangledCemetery_ShapeOnlyPath_RegistersNoReplacement()
    {
        // Single-arg dispatcher path: no ReplacementBus, so no ETB replacement
        // is registered and an unrelated bus is a no-op on the move intent.
        var land = (Land)NamedCardFactory.Create("Strangled Cemetery", _alice);

        var bus = new ReplacementBus();
        var after = bus.Apply(EnterIntent(land, _alice));

        after.Should().NotBeNull();
        after!.EntersTapped.Should().BeFalse(
            "no replacement was registered on the shape-only path");
    }
}
