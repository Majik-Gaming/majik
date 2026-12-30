using Majik.Core.Cards;
using Majik.Core.Cards.Types;

namespace Majik.Core.Definitions;

public abstract partial record LinkDef
{
    /// <summary>"The chosen creature", "the chosen color": what the source's as-enters
    /// choice of <see cref="Slot"/> (CR 614.12) was.</summary>
    public sealed record Chosen(ChoiceSlot Slot) : LinkDef
    {
        internal override ChoiceSlot ReadsSlot => Slot;

        internal override object? Read(EffectContext context)
        {
            var choices = context.SourceView.Choices;
            switch (Slot)
            {
                case ChoiceSlot.Creature:
                    // CR 400.7 — a chosen creature that left and came back is a new object.
                    if (choices.CreatureCopyEffect != context.Resolution.CopyEffect || choices.Creature is not { } reference)
                        return null;
                    var game = context.Controller.Game;
                    return game is not null
                        ? game.TryGet(reference) as Permanent
                        : context.Controller.Zones.Battlefield.GetCards()
                            .OfType<Permanent>().FirstOrDefault(c => c.Ref == reference);
                case ChoiceSlot.CreatureType:
                    return choices.CreatureTypeCopyEffect == context.Resolution.CopyEffect ? choices.CreatureType : null;
                case ChoiceSlot.CardName: return choices.CardName;
                case ChoiceSlot.Color:
                    return choices.ColorCopyEffect == context.Resolution.CopyEffect ? choices.Color : null;
                case ChoiceSlot.CardType:
                    return choices.CardTypeCopyEffect == context.Resolution.CopyEffect ? choices.CardType : null;
                case ChoiceSlot.Player: return choices.Player;
                default: throw new ArgumentOutOfRangeException(nameof(Slot), Slot, null);
            }
        }
    }
}
