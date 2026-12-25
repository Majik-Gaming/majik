using FluentAssertions;
using Majik.Core.CardData;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// A card row is one object for every game of the process, and it keeps what it
/// is asked for the first time (<see cref="CardEntity.IsImplemented"/>, the
/// printed faces, the would-die clause). <see cref="GameGraph.Describe"/> prints
/// a row's fields, so a first read by anyone else (an earlier test, a parallel
/// one, a deck check) must not look like a change of the game.
///
/// <para>Each test takes a row nothing has read, so the order of the tests does
/// not matter.</para>
/// </summary>
[Trait("Category", "Guard")]
public sealed class GameGraphCardRowTests
{
    private static CardEntity UnreadRow()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Lightning Bolt")!;
        return EmbeddedCardRepository.DeriveImplemented(new CardEntity
        {
            Name = row.Name,
            ManaCost = row.ManaCost,
            TypeLine = row.TypeLine,
            OracleText = row.OracleText,
        });
    }

    [Fact]
    public void AFirstReadByAnyoneElse_IsNoChangeOfTheGame()
    {
        var row = UnreadRow();
        var before = GameGraph.Of(row).Describe();

        // Every property, so that a lazy value added later is read here without being listed.
        foreach (var property in typeof(CardEntity).GetProperties(
                     System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public))
            _ = property.GetValue(row);

        GameGraph.Of(row).Describe().Should().Be(before);
    }

    /// <summary>A lazy field the walk does not read would be left for a later
    /// reader to fill, and the guards would depend on the order of the tests
    /// again: read it in <c>GameGraph.Fill</c>.</summary>
    [Fact]
    public void TheWalk_FillsEveryFieldARowKeeps()
    {
        var row = UnreadRow();

        GameGraph.Of(row);

        var fields = typeof(CardEntity)
            .GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
            .Where(f => !f.IsInitOnly && !f.Name.StartsWith('<'))
            .ToList();
        fields.Should().NotBeEmpty();
        foreach (var field in fields)
        {
            var unset = field.FieldType.IsValueType ? Activator.CreateInstance(field.FieldType) : null;
            field.GetValue(row).Should().NotBe(unset, $"{field.Name} is filled by the walk");
        }
    }
}
