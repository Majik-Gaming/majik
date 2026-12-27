using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// CR 702.34a — the cost parts of a printed flashback. Parts the engine can
/// charge are parsed; any other part is returned as
/// <see cref="FlashbackDescriptor.UnsupportedCost"/> so the flashback is not
/// offered for less than its cost (issue 3609).
/// </summary>
public class FlashbackOracleParserCostShapeTests
{
    [Fact]
    public void ManaOnly_HasNoUnsupportedPart()
    {
        var fb = FlashbackOracleParser.TryParse("Draw two cards.\nFlashback {2}{R}");

        fb.Should().NotBeNull();
        fb!.ManaCost.Should().Be(Majik.Core.ValueObjects.ManaCost.Parse("{2}{R}"));
        fb.Parts.Should().BeEmpty();
        fb.UnsupportedCost.Should().BeNull();
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void AGrantAboveTheKeywordDoesNotSupplyItsCost(string newline)
    {
        const string grant = "Each instant and sorcery card in your graveyard gains flashback until end of turn.";
        var fb = FlashbackOracleParser.TryParse(grant + newline + "Flashback {4}{R} (Reminder text.)");

        fb.Should().NotBeNull();
        fb!.ManaCost.Should().Be(Majik.Core.ValueObjects.ManaCost.Parse("{4}{R}"));
        fb.UnsupportedCost.Should().BeNull();
        FlashbackOracleParser.TryParse(grant).Should().BeNull();
    }

    [Fact]
    public void BattleScreech_TapThreeUntappedWhiteCreatures_IsParsed()
    {
        var fb = FlashbackOracleParser.TryParse(
            "Create two 1/1 white Bird creature tokens with flying.\n" +
            "Flashback—Tap three untapped white creatures you control. (You may cast this card from your graveyard for its flashback cost. Then exile it.)");

        fb.Should().NotBeNull();
        fb!.ManaCost.IsZero.Should().BeTrue();
        fb.Parts.Should().Equal([new CostDef.TapPermanents(3, "white creatures")]);
        fb.UnsupportedCost.Should().BeNull();
    }

    [Fact]
    public void CabalTherapy_SacrificeACreature_IsParsed()
    {
        var fb = FlashbackOracleParser.TryParse("Flashback—Sacrifice a creature.");

        fb.Should().NotBeNull();
        fb!.ManaCost.IsZero.Should().BeTrue();
        fb.Parts.Should().ContainSingle().Which.Should().BeOfType<CostDef.Sacrifice>().Which.Noun.Should().Be("a creature");
        fb.UnsupportedCost.Should().BeNull();
    }

    [Fact]
    public void DeepAnalysis_ManaAndPayLife_IsParsed()
    {
        var fb = FlashbackOracleParser.TryParse(
            "Target player draws two cards.\nFlashback—{1}{U}, Pay 3 life. (You may cast this card from your graveyard for its flashback cost. Then exile it.)");

        fb.Should().NotBeNull();
        fb!.ManaCost.Should().Be(Majik.Core.ValueObjects.ManaCost.Parse("{1}{U}"));
        fb.Parts.Should().Equal([new CostDef.Life(3)]);
        fb.UnsupportedCost.Should().BeNull();
    }

    [Fact]
    public void ACostWithNoRow_IsReportedAsUnsupported()
    {
        var fb = FlashbackOracleParser.TryParse("Draw a card.\nFlashback—{R}, Discard X cards.");

        fb.Should().NotBeNull();
        fb!.UnsupportedCost.Should().Be("{R}, Discard X cards");
    }
}
