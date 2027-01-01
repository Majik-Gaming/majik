using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions.Storage;
using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

[Trait("Category", "Guard")]
public sealed partial class NewCardDefinitionGuardTests(ITestOutputHelper output, NewCardDefinitionFixture fixture)
    : IClassFixture<NewCardDefinitionFixture>
{
    private NewCardDefinitionFixture Fixture { get; } = fixture;
    private ITestOutputHelper Output { get; } = output;

    [Fact]
    public void LinkedKickerIsReadOnTheSuppliedRow()
    {
        var row = new CardEntity
        {
            Name = "Zz Fixture Sanctifier",
            Layout = "normal",
            TypeLine = "Creature — Kor Cleric",
            ManaCost = "{2}{W}",
            Power = "2",
            Toughness = "3",
            OracleText = "Kicker {W}\nWhen this creature enters, if it was kicked, destroy target artifact or enchantment.",
        };
        Assert.Null(EmbeddedCardRepository.Shared.GetByName(row.Name));
        Assert.Empty(Differences(row.Name, DefinitionGenerator.Generate(row),
            source => DefinitionText.Write(source.ClassName, source.Definition), expected: null));
    }

    [Fact]
    public void ALevelerIsReadOnTheSuppliedRow()
    {
        const string name = "Joraga Treespeaker";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var renamed = new RenamedCard(row);
        var expected = DefinitionText.Write(DefinitionGenerator.ClassName(name), NamedCardFactory.DeclaredDefinitionOf(name)!);
        Assert.Null(EmbeddedCardRepository.Shared.GetByName(renamed.Row.Name));
        Assert.Empty(Differences(name, DefinitionGenerator.Generate(renamed.Row),
            generated => renamed.RestoreData(generated, DefinitionGenerator.ClassName(name)), expected));
    }

    [Fact]
    public void GeneratedDefinitionsAreIndependentOfTheCardName()
    {
        var cards = Fixture.Cards;
        Assert.NotEmpty(cards);
        var problems = new List<string>();
        foreach (var card in cards)
        {
            var entry = card.Entry;
            problems.AddRange(Differences(entry.Name, card.Result, generated => card.Renamed.RestoreData(generated, entry.ClassKey),
                DefinitionText.Write(entry.ClassKey, entry.Declaration)));
        }
        Output.WriteLine($"{cards.Count} generated cards checked under fresh names.");
        Assert.True(problems.Count == 0, "A new card with the text of one of these cards must get the same definition. Each was read again under "
            + "another name. When GeneratedDefinitionGuardTests fails too, repair what it names first.\n" + string.Join('\n', problems.Take(40)));
    }

    [Theory]
    [InlineData("Jana, Explorer")]
    [InlineData("Jana")]
    public void FacesWithOverlappingNamesKeepTheirOwnReferences(string frontName)
    {
        var row = new CardEntity
        {
            Name = $"{frontName} // Jana, Adventurer", Layout = "adventure", TypeLine = "Legendary Creature — Human // Sorcery — Adventure",
            Faces = [new(frontName, TypeLine: "Legendary Creature — Human", OracleText: "Whenever Jana attacks, draw a card."),
                new("Jana, Adventurer", TypeLine: "Sorcery — Adventure", OracleText: "Jana deals 1 damage to any target.")],
        };
        var faces = new RenamedCard(row).Row.Faces;
        var front = frontName == "Jana" ? faces[0].Name
            : SelfReference.ShortForms(faces[0].Name, faces[0].TypeLine!).Single(name => name.Shortened).Name;
        var inset = SelfReference.ShortForms(faces[1].Name, faces[1].TypeLine!).Single(name => name.Shortened).Name;
        Assert.Equal($"Whenever {front} attacks, draw a card.", faces[0].OracleText);
        Assert.Equal($"{inset} deals 1 damage to any target.", faces[1].OracleText);
    }

    [Fact]
    public void ACardThatNamesItselfAsAnObjectNamesTheNewCard()
    {
        var row = new CardEntity
        {
            Name = "Zz Fixture Rat", Layout = "normal", TypeLine = "Creature — Rat",
            OracleText = "A deck can have any number of cards named Zz Fixture Rat.\nWhen this creature enters, search for a card named Zz Fixture Rat King.",
        };
        var renamed = new RenamedCard(row).Row;
        Assert.Equal($"A deck can have any number of cards named {renamed.Name}.\nWhen this creature enters, search for a card named Zz Fixture Rat King.",
            renamed.OracleText);
    }

    [Theory]
    [InlineData("Zz Fixture Sentinel", true)]
    [InlineData("Zz Fixture Other Sentinel", false)]
    public void AnAttachmentConditionCanNameItsSourceOutsideThePool(string named, bool generates)
    {
        var row = new CardEntity
        {
            Name = "Zz Fixture Sentinel", Layout = "normal", TypeLine = "Artifact — Equipment",
            ManaCost = "{1}{W}",
            OracleText = "Equipped creature gets +2/+0. It gets an additional +0/+2 and has first strike "
                + $"as long as an Equipment named {named} is attached to a creature you control.\nEquip {{2}}",
        };
        Assert.Null(EmbeddedCardRepository.Shared.GetByName(named));
        var result = DefinitionGenerator.Generate(row);
        Assert.True((result.Card is not null) == generates, string.Join("; ", result.Refusals));
    }

    [Fact]
    public void ReaderThatRequiresTheOriginalNameFailsTheCheck()
    {
        var row = new CardEntity { Name = "Zz Fixture Guardian", Layout = "normal", TypeLine = "Creature — Bird",
            ManaCost = "{2}{W}", Power = "2", Toughness = "3", OracleText = "Flying" };
        var renamed = new RenamedCard(row);
        var reader = new NameBoundReader(row.Name);
        var original = Assert.IsType<GeneratedCard>(DefinitionGenerator.Generate(row, [reader]).Card);
        var problems = Differences(row.Name, DefinitionGenerator.Generate(renamed.Row, [reader]), card => renamed.RestoreData(card, original.ClassName),
            DefinitionText.Write(original.ClassName, original.Definition));
        Assert.Contains("not read whole by any family", Assert.Single(problems), StringComparison.Ordinal);
    }

    private static IEnumerable<string> Differences(string name, GenerationResult generated,
        Func<GeneratedCard, byte[]> write, byte[]? expected)
    {
        if (generated.Card is not { } card)
            return [$"{name}: the same text under another name is refused: {string.Join("; ", generated.Refusals)}. A reader asks for this "
                + "card's name, or looks the card up by name. Read the row it is given (DefineOn), not EmbeddedCardRepository."];

        try
        {
            var bytes = write(card);
            if (expected is null || bytes.AsSpan().SequenceEqual(expected)) return [];
            var originalLines = Encoding.UTF8.GetString(expected).Split('\n');
            var renamedLines = Encoding.UTF8.GetString(bytes).Split('\n');
            return [$"{name}: the renamed card writes a different definition. Read the supplied card row and its self-references.\n"
                + $"  Declared definition: {FirstOnlyIn(originalLines, renamedLines)}\n  Renamed card:   {FirstOnlyIn(renamedLines, originalLines)}"];
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException)
        {
            return [$"{name}: the renamed definition could not be written: {error.Message}"];
        }
    }

    private static string FirstOnlyIn(string[] lines, string[] others) =>
        lines.Except(others).FirstOrDefault(line => !string.IsNullOrWhiteSpace(line))?.Trim() ?? "(no line of its own)";

    private sealed class NameBoundReader(string name) : WholeLineFamily("fixture-name-bound", "CR 702.9")
    {
        protected override LineReading? ReadLine(string text, CardEntity? card) =>
            card?.Name == name && text == "Flying" ? new(Name, text) : null;

        protected override string? PrintLine(LineReading reading) => reading.Parameters;

        public override Majik.Core.Definitions.Seq<Majik.Core.Layers.AbilityDef>? Define(LineReading reading) =>
            Majik.Core.Definitions.Seq.Of<Majik.Core.Layers.AbilityDef>(new Majik.Core.Layers.AbilityDef.Keyword("flying"));
    }
}

/// <summary>Generate the renamed cards once for both guards.</summary>
public sealed class NewCardDefinitionFixture
{
    private readonly Lazy<IReadOnlyList<RenamedDefinition>> _cards = new(() =>
    {
        var pool = EmbeddedCardRepository.Shared;
        return [.. GeneratedCardInventory.Entries.OrderBy(entry => entry.Name, StringComparer.Ordinal).Select(entry =>
        {
            var original = pool.GetByName(entry.Name);
            if (original is null || original.Name != entry.Name) throw new InvalidOperationException($"No card data row for {entry.Name}.");
            var renamed = new RenamedCard(original);
            return new RenamedDefinition(entry, renamed, DefinitionGenerator.Generate(renamed.Row));
        })];
    });

    internal IReadOnlyList<RenamedDefinition> Cards => _cards.Value;

    internal sealed record RenamedDefinition(GeneratedCardInventory.Entry Entry, RenamedCard Renamed, GenerationResult Result);
}
