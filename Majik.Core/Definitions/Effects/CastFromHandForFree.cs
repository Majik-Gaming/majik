using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Game;
using Majik.Core.Game.Casting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 608.2g, 118.9. Offer one spell from the controller's current hand
    /// during resolution, with a limit on the mana value of the resulting spell.</summary>
    [CastsWhileResolving]
    public sealed record CastFromHandForFree(QuantityDef Maximum) : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Maximum.EventAmountOffer;

        public CastFromHandForFree(int maximumManaValue) : this(QuantityDef.Of(maximumManaValue)) { }

        internal override bool ReadsAnnouncedX => Maximum == QuantityDef.AnnouncedX;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Maximum is QuantityDef.Fixed { Value: >= 0 and < int.MaxValue } fixedValue)
                return $"new EffectDef.CastFromHandForFree({DefinitionLiterals.Number(fixedValue.Value)})";
            return ReadsAnnouncedX && Maximum.SourceIn(writer) is { } bound
                ? $"new EffectDef.CastFromHandForFree({bound})" : null;
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.Controller.HasLost) return;
            // CR 107.3, 608.2c. Read the resolving spell's X once, independently of damage or of the proposed cast.
            var maximum = Maximum.Evaluate(context);
            if (maximum < 0) return;
            await new ResolvingCastOffer(context.Controller, EffectCast.WithoutPayingUpTo(maximum))
                .FromHandAsync(context.Resolution).ConfigureAwait(false);
        }
    }
}
