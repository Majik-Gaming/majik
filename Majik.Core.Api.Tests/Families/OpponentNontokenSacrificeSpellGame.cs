using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Kind = Majik.Core.Definitions.EffectDef.NontokenSacrificeKind;

namespace Majik.Core.Api.Tests.Families;

internal sealed class OpponentNontokenSacrificeSpellGame : BoardSpellGame
{
    internal override string Row => OpponentsSacrificeNontokenSpellRow.Partition;
    internal override string Words => OpponentNontokenSacrificeInAGameTests.Words[..^1].ToLowerInvariant();

    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("each opponent", "each player", StringComparison.Ordinal),
        Words.Replace("nontoken ", "", StringComparison.Ordinal),
        Words.Replace("of their choice", "if able", StringComparison.Ordinal),
    ];

    internal static string PermanentOfKind(Kind kind) => kind switch
    {
        Kind.Artifact or Kind.ArtifactOrEnchantment => "Mind Stone",
        Kind.Enchantment => "Glorious Anthem",
        _ => "Grizzly Bears",
    };

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var effect = OpponentsSacrificeNontokenEffectFamily.ReadWords(words)!;
        var pick = game.Place(foe, PermanentOfKind(effect.Kind));
        return new Board(() => pick.Zone.ToString(), nameof(ZoneType.Graveyard));
    }
}

public sealed class OpponentNontokenSacrificeRowProofTests
{
    private const string Family = InstructionSpellFamily.FamilyName;
    private const string Partition = OpponentsSacrificeNontokenSpellRow.Partition;

    [Fact, ProvesFamily("line." + Family, Scenario.Baseline, Partition = Partition)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(Family, $"{Partition};{new OpponentNontokenSacrificeSpellGame().Words}"));

    [Theory]
    [InlineData("permanent", Kind.Permanent)]
    [InlineData("creature", Kind.Creature)]
    [InlineData("artifact", Kind.Artifact)]
    [InlineData("enchantment", Kind.Enchantment)]
    [InlineData("artifact or enchantment", Kind.ArtifactOrEnchantment)]
    [InlineData("creature or planeswalker", Kind.CreatureOrPlaneswalker)]
    public void SpellAndChapterReadAndPrintTheSameInstruction(string noun, Kind kind)
    {
        var words = $"Each opponent sacrifices a nontoken {noun} of their choice.";
        var spellHost = new Majik.Core.CardData.CardEntity
        {
            Name = "Sacrifice Fixture", TypeLine = "Instant", Layout = "normal", ManaCost = "{B}", OracleText = words,
        };
        var spell = new InstructionSpellFamily();
        var spellReading = spell.Read(spellHost, words);
        spellReading.Should().NotBeNull();
        spell.TryRender(spellReading!).Should().Be(words);
        spell.DefineSpell(spellReading!)!.Effect.Should().Be(new EffectDef.OpponentsSacrificeNontoken(kind));
        var chapterWords = "I — " + words;
        var chapter = new ChapterLineFamily();
        var chapterReading = chapter.Read(ChapterSagaGame.Row(chapterWords), chapterWords);
        chapterReading.Should().NotBeNull();
        chapter.TryRender(chapterReading!).Should().Be(chapterWords);
    }
}
