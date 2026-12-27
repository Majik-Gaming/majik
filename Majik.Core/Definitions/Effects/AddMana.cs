using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 106.3, 106.4, 608.2h. Add the resolved amount of one mana type to the controller's pool.</summary>
    public sealed record AddMana(ManaColor Type, QuantityDef Amount) : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Amount.EventAmountOffer;

        internal override bool ReadsAnnouncedX => Amount == QuantityDef.AnnouncedX;

        internal override ValueTask Resolve(EffectContext context)
        {
            var amount = Amount.Evaluate(context);
            return amount > 0
                ? context.Controller.AddManaToPoolAsync(ManaCost.OfType(Type, amount),
                    context.Resolution.ManaSource(context.SourceCard), ManaDuration.Step, context.Resolution)
                : ValueTask.CompletedTask;
        }

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Amount.SourceIn(writer) is { } amount
                ? writer.Using("Majik.Core.ValueObjects", $"new EffectDef.AddMana(ManaColor.{Type}, {amount})")
                : null;
    }
}
