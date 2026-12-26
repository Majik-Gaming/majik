using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Tests.Definitions;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #6199, CR 305.6 — every land of the pool that prints a basic land type, whatever builds it (a named factory,
/// a JSON record, a typed definition or the Oracle text), has exactly one ability for each printed type, marked
/// with that type (<see cref="ManaAbility.GivenBy"/>), in printed order. One built as a plain ability would stay
/// after the land loses the type, and would be offered beside the type's own.
/// </summary>
[Trait("Category", "Guard")]
public sealed partial class PrintedLandTypeManaGuardTests(ITestOutputHelper output)
{
    [GeneratedRegex(@"\([^()]*\)")]
    private static partial Regex Reminder();

    [Fact]
    public async Task EveryPrintedBasicTypeGivesOneMarkedAbility()
    {
        var rows = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(row => BasicLandManaColors.Map.Keys.Any(type => row.TypeLine?.Contains(type.ToString(), StringComparison.Ordinal) == true))
            .OrderBy(row => row.Name, StringComparer.Ordinal).ToList();

        var results = await GuardSweep.SelectAsync(rows, row =>
        {
            using var game = new TestGame();
            var found = new List<(string Name, string? Failure)>();
            foreach (var (name, built) in CopiedTriggersGuardTests.Faces(game, row))
            {
                var printed = built.Subtypes.Where(BasicLandManaColors.IsBasicLandSubtype).ToList();
                if (!CurrentCharacteristics.HasType(built, CardType.Land) || printed.Count == 0) continue;
                var land = game.Place(game.Bob, built);
                var effective = EffectiveManaAbilities.For(land, game.Services.Effects).Cast<ManaAbility>().ToList();
                var marked = effective.Where(a => a.GivenBy is not null).ToList();
                var text = row.Faces.FirstOrDefault(f => f.Name == name)?.OracleText ?? row.OracleText ?? "";
                var ownClause = Reminder().Replace(text, "").Contains("Add ", StringComparison.Ordinal);
                string? failure = null;
                if (!marked.Select(a => a.GivenBy!.Value).SequenceEqual(printed))
                    failure = $"types {string.Join(",", printed)} give {string.Join(",", marked.Select(a => a.GivenBy))}";
                else if (marked.Any(a => !land.Abilities.Contains(a)))
                    failure = "a printed type's ability is not on the card";
                else if (marked.Any(a => a.ManaGenerated.ToString() != BasicLandManaColors.Map[a.GivenBy!.Value]))
                    failure = "an ability makes another type's mana";
                else if (effective.Count != marked.Count && !ownClause)
                    failure = $"{effective.Count - marked.Count} unmarked mana abilities and no mana clause of its own";
                found.Add((name, failure));
            }
            return Task.FromResult(found);
        });

        var lands = results.SelectMany(r => r).ToList();
        output.WriteLine($"{lands.Count} lands with a printed basic land type built");
        lands.Select(l => l.Name).Should().Contain(["Forest", "Snow-Covered Island", "Dryad Arbor", "Steam Vents",
            "Tropical Island", "Savai Triome", "Mystic Sanctuary", "Murmuring Bosk"]);
        lands.Where(l => l.Failure is not null).Select(l => $"{l.Name}: {l.Failure}").Should().BeEmpty();
    }
}
