using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"[Types] you control don't untap during your next untap step" or
    /// "[types] target player controls don't untap during that player's next
    /// untap step" (CR 502.3): whatever of those types that player controls then
    /// (CR 611.2c). <paramref name="TargetSlot"/> names the player; null is
    /// "you" (CR 109.5).</summary>
    internal sealed record SkipNextUntapStep(int? TargetSlot, Seq<CardType> Types) : EffectDef
    {
        // A tempo play against the player it names, as tapping their permanents is.
        internal override Cards.BotIntent Intent => TargetSlot is null ? Cards.BotIntent.None : Cards.BotIntent.Removal;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            writer.Using("Majik.Core.Cards.Types",
                $"new EffectDef.SkipNextUntapStep({(TargetSlot is { } slot ? DefinitionLiterals.Number(slot) : "null")}, "
                + $"Seq.Of({string.Join(", ", Types.Select(type => $"CardType.{type}"))}))");

        internal override ValueTask Resolve(EffectContext context)
        {
            // An illegal target is not among the picks (CR 608.2b).
            var player = TargetSlot is { } slot ? context.Target(slot) as Player : context.Controller;
            if (player is not null) UntapStepRestrictions.SkipNextUntapStepOf(player, [.. Types]);
            return ValueTask.CompletedTask;
        }
    }
}
