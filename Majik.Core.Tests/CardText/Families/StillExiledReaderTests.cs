using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class StillExiledReaderTests
{
    private const string Name = "Dragonhawk, Fate's Tempest";

    private static (LineReading Reading, TriggeredAbilityDef Frame, string Printed) Line()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Name)!;
        var printed = PrintedLines.Of(card).Single(line => line.Number == 2);
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, printed));
        return (reading, Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!)), printed.RecordText);
    }

    [Fact]
    public void TheWholeLineReadsAndWritesTheExileAndTheLaterDamage()
    {
        var (reading, ability, printed) = Line();
        var family = new TriggeredLineFamily();

        Assert.Equal(printed, family.TryRender(reading));
        Assert.IsType<TriggerDef.EntersOrAttacksSelf>(ability.When);
        var whereX = Assert.IsType<EffectDef.WhereX>(ability.Effect);
        var exile = Assert.IsType<EffectDef.ExileTopForPlay>(whereX.Then);
        Assert.Equal(QuantityDef.AnnouncedX, exile.Count);
        Assert.Equal(ExilePlayExpiry.UntilYourNextEndStep, exile.Expiry);
        Assert.Equal(new StillExiledDef.DamageEachOpponent(2), exile.StillExiled);
        Assert.NotNull(((IAbilitySourceWriter)family).TryWriteAbility(ability, Name));
    }

    [Fact]
    public void TheWriterRefusesUnprovedFrames()
    {
        IAbilitySourceWriter writer = new TriggeredLineFamily();
        var (_, frame, _) = Line();
        var whereX = (EffectDef.WhereX)frame.Effect;
        var exile = (EffectDef.ExileTopForPlay)whereX.Then;
        TriggeredAbilityDef With(EffectDef.ExileTopForPlay changed) =>
            new(frame.When, whereX with { Then = changed });
        TriggeredAbilityDef[] mutations =
        [
            frame with { Optional = true },
            new(new TriggerDef.EntersSelf("Dragonhawk"), frame.Effect),
            With(exile with { Expiry = ExilePlayExpiry.EndOfTurn }),
            With(exile with { StillExiled = new StillExiledDef.DamageEachOpponent(0) }),
            new(frame.When, exile),
        ];

        Assert.NotNull(writer.TryWriteAbility(frame, Name));
        Assert.All(mutations, mutation => Assert.Null(writer.TryWriteAbility(mutation, Name)));
    }
}
