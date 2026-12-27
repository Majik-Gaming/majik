using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.20. Reveal through the first match, then place it and the other revealed cards.</summary>
    public sealed record RevealToMatch(RevealMatch Match, RevealHitDestination Hit, RevealRemainderDestination Remainder) : EffectDef
    {
        internal override BotIntent Intent => Hit is RevealHitDestination.Battlefield or RevealHitDestination.BattlefieldTapped
            ? BotIntent.Ramp : BotIntent.CardAdvantage;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            writer.Using("Majik.Core.Zones", $"new EffectDef.RevealToMatch(RevealMatch.{Match}, RevealHitDestination.{Hit}, RevealRemainderDestination.{Remainder})");

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            var resolution = context.Resolution;
            var match = Match == RevealMatch.ChosenKind
                ? await LibraryRevealUntil.ChooseKindAsync(player, resolution).ConfigureAwait(false)
                : Match;
            await LibraryRevealUntil.ResolveAsync(player, resolution, context.SourceName, match, Hit, Remainder)
                .ConfigureAwait(false);
        }
    }
}
