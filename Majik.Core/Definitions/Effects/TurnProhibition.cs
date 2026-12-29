using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Rules;

namespace Majik.Core.Definitions;

internal enum ProhibitedAction { GainLife, PreventDamage, CastNoncreatureSpells }
internal enum ProhibitionScope { All, Opponents, Target }

public abstract partial record EffectDef
{
    /// <summary>A resolving instruction forbids an action for a stated duration (CR 101.2, 109.5,
    /// 119.7, 514.2, 611.2a, 615.12). The restriction outlives its source (CR 113.7a).</summary>
    internal sealed record TurnProhibition : EffectDef
    {
        public TurnProhibition(ProhibitedAction action, ProhibitionScope scope, DurationDef duration, int? targetSlot = null)
        {
            var supported = (action, scope) switch
            {
                (ProhibitedAction.GainLife, ProhibitionScope.All or ProhibitionScope.Opponents)
                    or (ProhibitedAction.PreventDamage, ProhibitionScope.All) =>
                    duration == DurationDef.UntilEndOfTurn && targetSlot is null,
                (ProhibitedAction.CastNoncreatureSpells, ProhibitionScope.Target) =>
                    duration == DurationDef.UntilYourNextTurn && targetSlot is >= 0,
                _ => false,
            };
            if (!supported) throw new ArgumentException("Unsupported scope or duration for this prohibition.", nameof(scope));
            Action = action;
            Scope = scope;
            Duration = duration;
            TargetSlot = targetSlot;
        }

        public ProhibitedAction Action { get; }
        public ProhibitionScope Scope { get; }
        public DurationDef Duration { get; }
        public int? TargetSlot { get; }

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            writer.Using("Majik.Core.Layers", $"new EffectDef.TurnProhibition(ProhibitedAction.{Action}, ProhibitionScope.{Scope}, "
                + $"DurationDef.{(Duration == DurationDef.UntilEndOfTurn ? "UntilEndOfTurn" : "UntilYourNextTurn")}"
                + (TargetSlot is int slot ? $", {DefinitionLiterals.Number(slot)})" : ")"));

        internal override ValueTask Resolve(EffectContext context)
        {
            var controller = ResolvingGame.PlayerFor(context.Resolution, context.Controller);
            switch (Action)
            {
                case ProhibitedAction.GainLife:
                    CantGainLife.RegisterThisTurn(controller, Scope == ProhibitionScope.Opponents, context.SourceCard);
                    break;
                case ProhibitedAction.PreventDamage:
                    DamageFunnel.DamageCantBePreventedThisTurn(controller.Replacements);
                    break;
                case ProhibitedAction.CastNoncreatureSpells:
                    if (context.Target(TargetSlot!.Value) is Player { HasLost: false } player
                        && ResolvingGame.Effects(context.Resolution, null) is { } effects)
                        CastingRestrictions.AddNoncreatureSpellRestrictionUntilNextTurn(player, controller, effects);
                    break;
            }
            return ValueTask.CompletedTask;
        }
    }
}
