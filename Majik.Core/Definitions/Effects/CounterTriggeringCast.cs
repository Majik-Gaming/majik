using Majik.Core.Abilities;
using Majik.Core.Costs;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Counter that spell" (CR 608.2h, 701.6a): the exact spell named by the event, without a target
    /// (CR 115.10). A targeting spell can be a copy (CR 707.10c). The discard belongs to its controller (CR 118.12a).
    /// A spell that can't be countered stays (CR 101.2).</summary>
    internal sealed record CounterTriggeringCast(bool TargetingSpell = false, bool UnlessControllerDiscards = false) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Counter;

        internal override bool NamesTriggeringCast => !TargetingSpell;

        internal override string CastInstructionOnStack(IReadOnlyList<Targeting.TargetSpec> targets) =>
            CardText.Families.CounterCastRow.WordsOf(this);

        internal override string SourceIn(DefinitionSourceWriter writer) => this == new CounterTriggeringCast()
            ? "new EffectDef.CounterTriggeringCast()"
            : $"new EffectDef.CounterTriggeringCast(TargetingSpell: {(TargetingSpell ? "true" : "false")}, "
                + $"UnlessControllerDiscards: {(UnlessControllerDiscards ? "true" : "false")})";

        internal override string SourceInCastTrigger(DefinitionSourceWriter writer) => SourceIn(writer);

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var spell = TargetingSpell ? resolution.TargetingEntry as ISpell : resolution.TriggeringCastSpell;
            var stack = ResolvingGame.Stack(resolution, null);
            if (spell is null || stack is null || !stack.Contains(spell)) return;
            if (UnlessControllerDiscards && await PayUnlessCounterRider.TryPayUnlessAsync(
                spell, ManaCost.Zero, resolution, [new DiscardACardCost()], context.SourceCard).ConfigureAwait(false)) return;
            OracleSpellBinder.CounterSpell(stack, spell);
        }
    }
}
