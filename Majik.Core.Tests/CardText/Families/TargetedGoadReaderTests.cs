using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class TargetedGoadReaderTests
{
    [Fact]
    public void EmbeddedSecondLineReadsAndWritesOneMandatoryCreatureTarget()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Vengeful Ancestor")!;
        var printed = PrintedLines.Of(card).Single(line => line.Number == 2);
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, printed));
        Assert.Equal(printed.RecordText, family.TryRender(reading));
        var ability = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!));
        Assert.IsType<TriggerDef.EntersOrAttacksSelf>(ability.When);
        Assert.Equal(new EffectDef.Goad(new Affected.Target(0), DurationDef.UntilYourNextTurn), ability.Effect);
        Assert.False(ability.Optional);
        Assert.Equal(TargetSpec.CreaturePermanent, Assert.Single(ability.Targets));
        Assert.NotNull(((IAbilitySourceWriter)family).TryWriteAbility(ability, card.Name));
    }

    [Fact]
    public void TheWriterRefusesUnprovedFramesIncludingOtherSlotsAndDurations()
    {
        IAbilitySourceWriter writer = new TriggeredLineFamily();
        var trigger = new TriggerDef.EntersOrAttacksSelf("this creature");
        var goad = new EffectDef.Goad(new Affected.Target(0), DurationDef.UntilYourNextTurn);
        var targets = Seq.Of(TargetSpec.CreaturePermanent);
        var frame = new TriggeredAbilityDef(trigger, goad, targets);
        TriggeredAbilityDef[] mutations =
        [
            frame with { Optional = true },
            frame with { EachModeOncePerTurn = true },
            new(new TriggerDef.EntersSelf("this creature"), goad, targets),
            new(trigger, goad, Seq.Of(TargetSpec.CreaturePermanentYouDontControl)),
            new(trigger, goad with { Who = new Affected.Target(1) }, targets),
            new(trigger, goad with { Duration = DurationDef.Indefinite }, targets),
            new(trigger, goad, Seq.Of(TargetSpec.CreaturePermanent, TargetSpec.CreaturePermanent)),
        ];
        Assert.NotNull(writer.TryWriteAbility(frame, "Fixture"));
        Assert.All(mutations, mutation => Assert.Null(writer.TryWriteAbility(mutation, "Fixture")));
    }
}
