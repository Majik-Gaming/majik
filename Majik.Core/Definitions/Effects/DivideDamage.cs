using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 601.2d and 608.2b — divide a characteristic amount while casting.
    /// At resolution the recorded position keeps its assigned amount even when other targets are illegal.</summary>
    internal sealed record DivideDamage(int TargetSlot, QuantityDef.InView Amount) : EffectDef
    {
        internal DamageDivisionSpec Division => new(0, TargetSlot) { AnnouncementAmount = Amount.Expression };

        internal override BotIntent Intent => BotIntent.Burn;

        internal override Func<SpellEmptinessProbe, bool>? WouldChangeSpell => probe => Division.TotalFor(probe.Caster) > 0;

        internal override ValueTask Resolve(EffectContext context) =>
            Fx.DealAnnouncedDividedDamageAsync(context.Resolution, TargetSlot);

        internal override string? SourceIn(DefinitionSourceWriter writer) => Amount.SourceIn(writer) is { } amount
            ? $"new EffectDef.DivideDamage({TargetSlot}, {amount})" : null;
    }
}
