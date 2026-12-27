using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>CR 508.6. "Each opponent attacking that player", using the recorded defender and live combat.</summary>
    public sealed record OpponentsAttackingThatPlayer : Affected
    {
        internal override bool OnlyWhileACreature => false;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new Affected.OpponentsAttackingThatPlayer()";

        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.Resolution.TriggeringPlayer is { IsInGame: true } attacked
                && context.Controller.Game?.Combat is { } combat
                ? combat.OpponentsAttackingPlayer(context.Controller, attacked)
                : [];
    }
}
