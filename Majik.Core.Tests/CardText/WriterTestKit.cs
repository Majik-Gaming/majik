using FluentAssertions;
using Majik.Console.Commands;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Layers;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// The helpers the tests of the definition generator and of each family's writer share (#6076): a pool row, the card the
/// generator writes for it, the reasons it writes none, and a card with abilities of the test's own.
/// </summary>
internal static class WriterTestKit
{
    internal static CardEntity Row(
        string name, string typeLine = "Creature — Bird", string? text = null, string? cost = "{1}{W}",
        string? power = "2", string? toughness = "2", string layout = "normal", IReadOnlyList<string>? indicator = null) => new()
    {
        Name = name,
        TypeLine = typeLine,
        OracleText = text,
        ManaCost = cost,
        Power = power,
        Toughness = toughness,
        Layout = layout,
        ColorIndicator = indicator,
        JoinedPool = "2026-12-07",
    };

    internal static CardEntity Pool(string name) => EmbeddedCardRepository.Shared.GetByName(name)!;

    internal static GeneratedCard Written(CardEntity row)
    {
        var result = DefinitionGenerator.Generate(row);
        result.Refusals.Should().BeEmpty($"{row.Name} should be written");
        return result.Card!;
    }

    internal static IReadOnlyList<string> Refused(CardEntity row)
    {
        var result = DefinitionGenerator.Generate(row);
        result.Card.Should().BeNull($"{row.Name} must get no definition");
        return result.Refusals;
    }

    /// <summary>The generated card <paramref name="card"/> with the abilities <paramref name="abilities"/> in place of its own.</summary>
    internal static GeneratedCard WithAbilities(GeneratedCard card, params AbilityDef[] abilities)
    {
        var builder = CardDefinition.Creature(card.Card, "{1}", 2, 2);
        foreach (var ability in abilities) builder.WithAbility(ability);
        return card with { Definition = builder.Build() };
    }

    /// <summary>A generated card of the test's own, a plain creature with the abilities <paramref name="abilities"/>.</summary>
    internal static GeneratedCard Hand(params AbilityDef[] abilities) =>
        WithAbilities(Written(Row("Zz Fixture Hand")), abilities);

    /// <summary>The file of <paramref name="row"/>'s generated card.</summary>
    internal static string FileOf(CardEntity row) => DefinitionSource.Write(Written(row));
}

/// <summary>A folder of its own for the <c>generate-definitions</c> command to write into.</summary>
internal sealed class GeneratedFolder : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("majik-generated-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    internal string Path => _folder;

    internal (int Exit, string Output) Run(params string[] args)
    {
        using var output = new StringWriter();
        var exit = GenerateDefinitionsCommand.Run([.. args, "--out", _folder], output);
        return (exit, output.ToString());
    }

    internal (int Exit, string Output) RunData(params string[] args) => Run(["--form", "data", .. args]);

    internal static string DataFile(string name) => DefinitionGenerator.ClassName(name) + DefinitionOutput.DataSuffix;

    internal CardDefinition ReadDefinition(string name) => DefinitionText.Read(
        File.ReadAllBytes(System.IO.Path.Combine(_folder, DataFile(name))), DefinitionGenerator.ClassName(name), name);

    internal string Read(string file) => File.ReadAllText(System.IO.Path.Combine(_folder, file));
}
