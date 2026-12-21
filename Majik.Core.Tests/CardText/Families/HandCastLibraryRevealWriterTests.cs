using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class HandCastLibraryRevealWriterTests
{
    private const string Line = "Whenever you cast a spell from your hand, reveal the top X cards of your library, "
        + "where X is that spell's mana value. You may cast a spell with mana value X or less from among cards "
        + "revealed this way without paying its mana cost. Put the rest on the bottom of your library in a random order.";

    [Fact]
    public void OnlyTheWholeOrdinaryLineReadsAndWritesTheTypedTrigger()
    {
        var family = new TriggeredLineFamily();
        var row = Row(Line);
        var reading = family.Read(row, Line).Should().BeOfType<LineReading>().Which;
        reading.Parameters.Should().StartWith(HandCastLibraryRevealPartition.Name + ";");
        family.TryRender(reading).Should().Be(Line);
        family.Uncite(family.Cite(reading), row).Should().Be(reading);
        var frame = family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<TriggeredAbilityDef>().Which;
        frame.When.Should().Be(new TriggerDef.SpellCastFromHand());
        frame.Effect.Should().Be(new EffectDef.RevealCastByTriggerManaValue());
        frame.Optional.Should().BeFalse();
        frame.Targets.Should().BeEmpty();
        ((IAbilitySourceWriter)family).TryWriteAbility(frame, row.Name).Should().NotBeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, Line).Should().BeTrue();
    }

    [Theory]
    [InlineData("from your hand", "from your graveyard")]
    [InlineData("a spell from your hand", "a spell")]
    [InlineData("that spell's mana value", "that spell's cost")]
    [InlineData("X or less", "less than X")]
    [InlineData("without paying its mana cost", "by paying its mana cost")]
    [InlineData("in a random order", "in any order")]
    public void AChangedOriginBoundPaymentOrBottomInstructionDoesNotRead(string word, string replacement)
    {
        var line = Line.Replace(word, replacement, StringComparison.Ordinal);
        var row = Row(line);
        Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, row, out _).Should().BeNull();
        new TriggeredLineFamily().Read(row, line).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, line).Should().BeFalse();
    }

    [Fact]
    public void TheQuotedAndStationLinesAndOtherTypedFramesCannotAcquireThisProof()
    {
        var family = new TriggeredLineFamily();
        foreach (var row in new[] { Row("Equipped creature has “Flying\n" + Line + "\nTrample.”"), Row("Station\n10+ | " + Line) })
        {
            family.Read(row, Line).Should().BeNull();
            OracleTriggeredAbilityBinder.InstallsFrame(row, Line).Should().BeFalse();
        }

        var cast = new TriggerDef.SpellCastFromHand();
        var effect = new EffectDef.RevealCastByTriggerManaValue();
        TriggeredAbilityDef[] nearMisses =
        [
            new(new TriggerDef.SpellCast(TriggerPlayer.APlayer, null), effect),
            new(cast, new EffectDef.Draw(QuantityDef.Of(1))),
            new TriggeredAbilityDef(cast, effect) { FunctionsIn = ZoneType.Graveyard },
        ];
        foreach (var frame in nearMisses)
        {
            TriggeredLinePartition.OwnerOf(frame).Should().BeOfType<HandCastLibraryRevealPartition>();
            ((IAbilitySourceWriter)family).TryWriteAbility(frame, "Fixture").Should().BeNull();
        }
    }

    private static CardEntity Row(string oracle) => new() { Name = "Fixture", TypeLine = "Enchantment", OracleText = oracle };
}
