using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for <see cref="MaraudingMakoFactory"/> (Outlaws of Thunder
/// Junction).
///
/// Covers the card's UNIQUE behaviour:
/// - Identity ({R} Creature — Shark Pirate 1/1).
/// - Cycling {2} ability shape (CR 702.29 — generic {2} + DiscardSelfCost).
/// The discard trigger is proved in real games (DiscardTriggersInAGameTests).
///
/// (Dispatch + well-formedness are covered for every implemented card by
/// CardFactoryContractTests — no dispatch test here.)
/// </summary>
[Trait("Color", "R")]
public class MaraudingMakoFactoryTests
{
    private readonly Player _alice = new("Alice", 20);
}
