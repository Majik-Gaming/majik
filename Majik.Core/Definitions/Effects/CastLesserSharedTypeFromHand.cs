using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 202.3e, 608.2g–h, 118.9. The cast offer compares each way with the announced
    /// mana value and types. The continuation happens only if no spell was cast.</summary>
    [CastsWhileResolving]
    internal sealed record CastLesserSharedTypeFromHand(CreateCreatureTokens Otherwise) : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds =>
            TriggerOffer.SpellManaValueAmount | TriggerOffer.CastSpellTypes | Otherwise.EventAmountNeeds;

        internal override string? SourceIn(DefinitionSourceWriter writer) => Otherwise.SourceIn(writer) is { } otherwise
            ? $"new EffectDef.CastLesserSharedTypeFromHand({otherwise})"
            : null;

        // The free cast has its own stack entry. Only the fallback resolves as part of this instruction.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Otherwise.CardsTakenFromLibrary(probe, player);

        public override bool TakesLife() => Otherwise.TakesLife();

        public override int LifeChange(LibraryTakeProbe probe, Player player) => Otherwise.LifeChange(probe, player);

        internal override async ValueTask Resolve(EffectContext context)
        {
            var controller = context.Controller;
            if (!controller.IsInGame) return;
            var types = context.Resolution.TriggeringCastTypes;
            if (context.Resolution.TriggeringAmount is > 0 and var maximum && types != ResolvingSpellKinds.Any)
            {
                var offer = EffectCast.WithoutPaying(maximum).OfKinds(types)
                    .WithTokenFallback(Otherwise);
                if (await new ResolvingCastOffer(controller, offer).FromHandAsync(context.Resolution).ConfigureAwait(false))
                    return;
            }

            if (controller.IsInGame)
                await Otherwise.Resolve(context).ConfigureAwait(false);
        }
    }
}
