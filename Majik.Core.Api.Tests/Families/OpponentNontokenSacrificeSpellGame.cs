using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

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

    internal static string PermanentThat(EffectDef.OpponentsSacrifice effect)
    {
        var noun = OpponentsSacrificeNontokenEffectFamily.Noun(effect.What)!;
        return noun.Contains("artifact", StringComparison.Ordinal) ? "Mind Stone"
            : noun.Contains("enchantment", StringComparison.Ordinal) ? "Glorious Anthem" : "Grizzly Bears";
    }

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var effect = OpponentsSacrificeNontokenEffectFamily.ReadWords(words)!;
        var pick = game.Place(foe, PermanentThat(effect));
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
    [InlineData("permanent", "")]
    [InlineData("creature", "Creature")]
    [InlineData("artifact", "Artifact")]
    [InlineData("enchantment", "Enchantment")]
    [InlineData("artifact or enchantment", "Artifact|Enchantment")]
    [InlineData("creature or planeswalker", "Creature|Planeswalker")]
    public void SpellAndChapterReadAndPrintTheSameInstruction(string noun, string types)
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
        spell.DefineSpell(spellReading!)!.Effect.Should().Be(new EffectDef.OpponentsSacrifice(types.Length == 0 ? !ObjectFilter.Token
            : !ObjectFilter.Token & types.Split('|').Select(type => ObjectFilter.Is(Enum.Parse<CardType>(type))).Aggregate((a, b) => a | b)));
        var chapterWords = "I — " + words;
        var chapter = new ChapterLineFamily();
        var chapterReading = chapter.Read(ChapterSagaGame.Row(chapterWords), chapterWords);
        chapterReading.Should().NotBeNull();
        chapter.TryRender(chapterReading!).Should().Be(chapterWords);
    }
}
