using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Copy the triggering cast if it targets a permanent or player. If no copy was made, draw
    /// (CR 101.2, 115.9b, 608.2h, 707.10). The test belongs to resolution (CR 603.4).</summary>
    internal sealed record CopyTriggeringCastOrDraw : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Fallback.EventAmountNeeds;

        internal CopyTriggeringCastOrDraw(CopySpell copy, Draw fallback)
        {
            if (copy.Subject is not SpellCopySubject.TriggeringCast)
                throw new ArgumentException("This instruction copies the cast that triggered it.", nameof(copy));
            Copy = copy;
            Fallback = fallback;
        }

        public CopySpell Copy { get; }
        public Draw Fallback { get; }

        internal override bool CopiesTriggeringCast => true;

        internal override string? SourceInCastTrigger(DefinitionSourceWriter writer) =>
            Copy.SourceInCastTrigger(writer) is { } copy && Fallback.SourceIn(writer) is { } fallback
                ? $"new EffectDef.CopyTriggeringCastOrDraw({copy}, {fallback})" : null;

        // The copy is a separate stack entry. Only the fallback can take cards during this resolution.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Fallback.CardsTakenFromLibrary(probe, player);

        public override bool TakesLife() => false;

        public override int LifeChange(LibraryTakeProbe probe, Player player) => 0;

        internal override async ValueTask Resolve(EffectContext context)
        {
            // The exact spell keeps its last announced choices when it leaves. Held targets still
            // distinguish a blinked permanent from the one that was targeted (CR 400.7, 608.2h).
            // Protection and hexproof can make a target illegal without changing its identity (CR 115.9b).
            if (context.Resolution.TriggeringCastSpell is Spell cast
                && cast.CurrentHeldTargets().Any(target =>
                    target is Permanent { IsPresentOnBattlefield: true, HasLeftTheGame: false } or Player { IsInGame: true })
                && await Copy.TryResolve(context).ConfigureAwait(false))
                return;

            if (context.Controller.IsInGame)
                await Fallback.Resolve(context).ConfigureAwait(false);
        }
    }
}
