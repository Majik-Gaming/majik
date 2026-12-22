using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class GoadedAttackerDamageReaderTests
{
    private static readonly TriggerDef.ObjectAttacks Goaded =
        new(ObjectFilter.Is(CardType.Creature), TriggerPlayer.APlayer, Goaded: true);

    [Fact]
    public void TheThirdLineReadsAndWritesDamageFromTheAttackerToItsController()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Vengeful Ancestor")!;
        var printed = PrintedLines.Of(card).Single(line => line.Number == 3);
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, printed));
        Assert.Equal(printed.RecordText, family.TryRender(reading));
        var ability = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!));
        Assert.Equal(Goaded, ability.When);
        Assert.Equal(new EffectDef.DealDamage(new Affected.TriggeringPermanentController(), QuantityDef.Of(1),
            new Affected.TriggeringPermanent()), ability.Effect);
        Assert.Empty(ability.Targets);
        Assert.False(ability.Optional);
        Assert.NotNull(((IAbilitySourceWriter)family).TryWriteAbility(ability, card.Name));
    }

    [Fact]
    public void TheWriterRefusesUnprovedFramesIncludingOtherScopesAmountsAndRecipients()
    {
        IAbilitySourceWriter writer = new TriggeredLineFamily();
        var damage = new EffectDef.DealDamage(new Affected.TriggeringPermanentController(), QuantityDef.Of(1),
            new Affected.TriggeringPermanent());
        var frame = new TriggeredAbilityDef(Goaded, damage);
        TriggeredAbilityDef[] mutations =
        [
            frame with { Optional = true },
            frame with { EachModeOncePerTurn = true },
            new(Goaded with { Goaded = false }, damage),
            new(Goaded with { Whose = TriggerPlayer.You }, damage),
            new(Goaded with { What = ObjectFilter.Is(CardSubtype.Dragon) }, damage),
            new(Goaded, new EffectDef.DealDamage(new Affected.TriggeringPermanentController(), QuantityDef.Of(2),
                new Affected.TriggeringPermanent())),
            new(Goaded, new EffectDef.DealDamage(new Affected.TriggeringPermanentController(), QuantityDef.Of(1))),
            new(new TriggerDef.ObjectAttacks(ObjectFilter.Is(CardSubtype.Dragon)), damage),
            new(Goaded, damage, Seq.Of(TargetSpec.CreaturePermanent)),
        ];
        Assert.NotNull(writer.TryWriteAbility(frame, "Fixture"));
        Assert.All(mutations, mutation => Assert.Null(writer.TryWriteAbility(mutation, "Fixture")));
    }
}
