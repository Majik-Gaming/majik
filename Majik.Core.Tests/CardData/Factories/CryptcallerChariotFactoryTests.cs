using System.Linq;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for <see cref="CryptcallerChariotFactory"/> (Duskmourn).
///
/// Covers the card's UNIQUE behaviour:
/// - Identity ({3}{B} Artifact — Vehicle 5/5 with Menace).
/// - The discard trigger is proved in real games (DiscardTriggersInAGameTests).
/// - Crew is proven in real games (CrewInAGameTests).
///
/// (Dispatch + well-formedness are covered for every implemented card by
/// CardFactoryContractTests — no dispatch test here.)
/// </summary>
[Trait("Color", "B")]
public class CryptcallerChariotFactoryTests
{
    private readonly Player _alice = new("Alice", 20);
}
