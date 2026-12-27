using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 113.7a, 401.4, 608.2g–h. Look privately and offer one free instant or sorcery bounded by the
    /// power of the permanent that sourced the ability.</summary>
    [CastsWhileResolving]
    internal sealed record LookAndCastBySourcePower(int Count, QuantityDef.SourcePower Ceiling) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.CardAdvantage;
        internal override string SelfWords => Ceiling.PrintedReference;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.LookAndCastBySourcePower({DefinitionLiterals.Number(Count)}, {Ceiling.SourceIn(writer)})";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            if (you.HasLost) return;

            using var showing = LookAtLibraryTop(context, Count, out var lookedAt);
            if (showing is null) return;
            var price = EffectCast.WithoutPayingUpTo(Ceiling.Evaluate(context))
                .OfKinds(ResolvingSpellKinds.Instant | ResolvingSpellKinds.Sorcery);
            await new ResolvingCastOffer(you, price)
                .FromLibraryAsync(context.Resolution, lookedAt, showing, revealed: false, showWhenNoCast: true)
                .ConfigureAwait(false);

            LibraryBottom.PutInRandomOrder(you, lookedAt, showing);
        }
    }
}
