using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Players.Agents;
using Majik.Core.Services;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Counter that spell" after a cast trigger (CR 608.2h, 701.6a): the exact spell whose cast fired this ability,
    /// and no target (CR 115.10). If it has left the stack nothing happens, also when the same card is cast again (CR 400.7).
    /// A spell that can't be countered stays (CR 101.2).</summary>
    internal sealed record CounterTriggeringCast : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Counter;

        // The ability keeps the exact spell its event named, the same as a copy of it does.
        internal override bool NamesTriggeringCast => true;

        internal override string CastInstructionOnStack(IReadOnlyList<Targeting.TargetSpec> targets) =>
            CardText.Families.CounterCastRow.Words;

        internal override string? SourceInCastTrigger(DefinitionSourceWriter writer) => "new EffectDef.CounterTriggeringCast()";

        internal override ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            if (resolution.TriggeringCastSpell is { } cast && ResolvingGame.Stack(resolution, null) is { } stack
                && stack.Contains(cast))
                OracleSpellBinder.CounterSpell(stack, cast);
            return ValueTask.CompletedTask;
        }
    }
}
