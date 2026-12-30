using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class KeywordListLinesInAGameTests
{
    private const string Akroma = "Akroma, Angel of Wrath";

    [Fact]
    public void Akroma_ReadsEightAbilities()
    {
        var family = new IntrinsicColorProtectionFamily();
        var row = EmbeddedCardRepository.Shared.GetByName(Akroma)!;

        var abilities = PrintedLines.Of(row).Where(line => line.Number > 0)
            .Select(line => family.Read(row, line)).OfType<LineReading>()
            .SelectMany(reading => family.Define(reading)!.Value).ToArray();

        abilities.OfType<AbilityDef.Keyword>().Select(keyword => keyword.Name).Should()
            .Equal("Flying", "First strike", "Vigilance", "Trample", "Haste");
        abilities.OfType<ColorProtectionDef>().Should().HaveCount(2);
    }
}
