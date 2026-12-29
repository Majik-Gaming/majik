using System.Collections.Concurrent;
using System.Reflection;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>A row has one fingerprint, whatever the other games of the process do between two builds of it.</summary>
[Trait("Category", "Guard")]
public sealed class BuiltFingerprintTests
{
    /// <summary>The merge queue failure of 2026-12-23: a payment in another test's game asked a cost of the card for its
    /// plain costs between two builds, the shared cost kept them, and the second build had more objects.</summary>
    [Fact]
    public void APaymentInAnotherGame_LeavesTheFingerprint()
    {
        // No printed card has this cost, so nothing else in the process has asked it.
        var row = BuiltFingerprint.Printing(EmbeddedCardRepository.Shared.GetByName("Scion of Glaciers")!,
            "{12}{U}: This creature gets +1/-1 until end of turn.");
        var before = BuiltFingerprint.Of(row);
        before.Keys.Should().Contain(key => key.StartsWith("ManaCost {12}{U}"), "the ability is built with its cost");

        ManaCost.Parse("{12}{U}").HybridResolutions();

        BuiltFingerprint.Same(before, BuiltFingerprint.Of(row)).Should().BeTrue();
    }

    [Theory]
    [InlineData("{2}{U}", "{3}{U}")]
    [InlineData("{U}", "{U}{U}")]
    [InlineData("{W/U}", "{W/B}")]
    [InlineData("{2/U}", "{U}")]
    [InlineData("{U/P}", "{U}")]
    [InlineData("{C}", "{1}")]
    [InlineData("{S}", "{1}")]
    public void AnotherCost_IsAnotherFingerprint(string cost, string other)
    {
        var scion = EmbeddedCardRepository.Shared.GetByName("Scion of Glaciers")!;
        Dictionary<string, int> With(string mana)
        {
            var row = BuiltFingerprint.Printing(scion, scion.OracleText!);
            row.ManaCost = mana;
            return BuiltFingerprint.Of(row);
        }

        BuiltFingerprint.Same(With(cost), With(cost)).Should().BeTrue();
        BuiltFingerprint.Same(With(cost), With(other)).Should().BeFalse();
    }

    /// <summary>A row keeps whether it is playable; a printing with other text is another card to ask about.</summary>
    [Fact]
    public void APrintingWithOtherText_IsAskedAgainWhetherItIsPlayable()
    {
        var bears = EmbeddedCardRepository.Shared.GetByName("Grizzly Bears")!;
        bears.IsImplemented.Should().BeTrue();

        BuiltFingerprint.Printing(bears, "Flying").IsImplemented.Should().BeFalse("its record was proved against other text");
    }

    /// <summary>What two games share is made once and never changes: a value kept on first use in one would make a
    /// fingerprint depend on the games before it. Every playable card the fingerprint is taken of: a definition reads no text.</summary>
    [Fact]
    [ExpectsContainedFault] // a flashback cost the engine cannot pay is reported as the card is built
    public void NoObjectTwoGamesShare_CanChange()
    {
        var repo = EmbeddedCardRepository.Shared;
        var rows = repo.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(row => row.CanonicalRow is null && row.Faces.Count == 0 && NamedCardFactory.DeclaredDefinitionOf(row.Name) is null).ToList();
        var refused = CardPlayability.RefusedIn(rows.Select(row => row.Name), repo).Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
        rows.RemoveAll(row => refused.Contains(row.Name));
        PlayablePool.Difference(rows.Select(row => row.Name), PlayablePool.OfOneFaceWithoutADefinition).Should().BeEmpty(
            "these and the cards with a definition are the whole playable pool");

        var changeable = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        var shared = 0;
        Parallel.ForEach(rows, new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) },
            () => new BuiltFingerprint.Types(),
            (row, _, types) =>
            {
                OutsideAnyTest.Run(() =>
                {
                    var other = BuiltFingerprint.Take(row, types).Objects;
                    foreach (var type in BuiltFingerprint.Take(row, types).Objects.Where(other.Contains).Select(o => o.GetType()).Distinct())
                    {
                        Interlocked.Increment(ref shared);
                        foreach (var field in ChangeableFields(type)) changeable.TryAdd($"{type}.{field}", row.Name);
                    }
                });
                return types;
            },
            _ => { });

        shared.Should().BeGreaterThanOrEqualTo(rows.Count, "every game shares the printed data and the empty lists");
        changeable.Select(entry => $"{entry.Key}, built for {entry.Value}").Order(StringComparer.Ordinal).Should().BeEmpty(
            "every game of the process shares this object: make the field init-only, or, for a value kept on first use, note "
            + "the object by its value in BuiltFingerprint, as a mana cost is");
    }

    private static IEnumerable<string> ChangeableFields(Type type)
    {
        for (var at = type; at?.Namespace?.StartsWith("Majik", StringComparison.Ordinal) == true; at = at.BaseType)
            foreach (var field in at.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (!field.IsInitOnly && !type.IsArray && !type.IsEnum) yield return field.Name;
    }
}
