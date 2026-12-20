using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of the whole-line reader and writer")]
public sealed class ExpendGraveyardReturnWriterTests
{
    private const string Line = "Whenever you expend 8, return up to one target permanent card from your graveyard to your hand.";
    private static readonly ExpendGraveyardReturnFamily Family = new();

    [Theory]
    [InlineData(8)]
    [InlineData(11)]
    public void ThePrintedNumberAndOptionalTargetRoundTrip(int threshold)
    {
        var text = Line.Replace("expend 8", $"expend {threshold}", StringComparison.Ordinal);
        var row = Row("Zz Expend Fixture", "Creature", text);
        var reading = Assert.IsType<LineReading>(Family.Read(row, text));
        Assert.Equal(text, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), row));
        var written = Written(row);
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(written.Definition.Faces[0].Abilities));
        Assert.Equal(new TriggerDef.Expend(threshold), frame.When);
        Assert.Equal(new EffectDef.ReturnCardFromGraveyard(0), frame.Effect);
        var target = Assert.Single(frame.Targets);
        Assert.Equal((0, 1), (target.Min, target.Max));
        Assert.Equal(ZoneType.Graveyard, Assert.IsType<Majik.Core.Targeting.ZoneSelector>(target.Filter).Zone);
        Assert.False(frame.Optional);
        Assert.Contains("Seq.Of(GraveyardTargetPhrase.UpToOnePermanent)", DefinitionSource.Write(written));
        Assert.Null(TargetSpecSource.TryWrite(target with { Min = 1 }));
        Assert.Null(TargetSpecSource.TryWrite(target with { Max = 2 }));
    }

    [Theory]
    [InlineData("expend 8", "expend 08")]
    [InlineData("expend 8", "expend 0")]
    [InlineData("return up to one", "you may return one")]
    [InlineData("up to one", "up to two")]
    [InlineData("target permanent card", "target nonland permanent card")]
    [InlineData("your graveyard", "an opponent's graveyard")]
    [InlineData("your hand.", "the battlefield.")]
    [InlineData("your hand.", "your hand. Draw a card.")]
    public void AdjacentEffectsAndBoundsHaveNoClaim(string phrase, string change)
    {
        var text = Line.Replace(phrase, change, StringComparison.Ordinal);
        Assert.Null(Family.Read(Row("Zz Expend Fixture", "Creature", text), text));
    }

    [Fact]
    public void AQuotedOrStationGrantCannotSupplyAnUnconditionalAbility()
    {
        var quoted = Row("Zz Expend Fixture", "Creature", $"This creature has \"Flying\n{Line}\"");
        var stationed = Row("Zz Expend Fixture", "Artifact — Spacecraft", $"Station\n4+ | {Line}");
        Assert.Null(Family.Read(quoted, Line));
        Assert.Null(Family.Read(stationed, Line));
        Assert.Null(Family.Read(Row("Zz Expend Fixture", "Instant", Line), Line));
    }
}
