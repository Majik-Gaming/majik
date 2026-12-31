using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Tap the chosen permanent and stop its activations until cleanup (CR 701.26a, 602.5, 611.2a, 514.2).</summary>
    public sealed record TapAndForbidActivation(Affected.Target Who) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Removal;

        internal override bool HasInstructionValue => true;

        internal override int? InstructionTargetValue(Game.GameContext game, object candidate) =>
            candidate is Permanent { Controller: { } controller } permanent
            && ContextOpponents.AreOpposed(game.Self, controller)
                ? Players.Agents.PermanentBanWorth.Activations(permanent, excludesMana: false, alreadyAttached: false)
                    + (permanent.IsTapped ? 0 : Math.Max(0, permanent.GetEffectivePower()))
                : 0;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who ? $"new EffectDef.TapAndForbidActivation({who})" : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var chosen = Who.Resolve(context);
            using var change = Fx.ChangeTogether(context.Controller);
            Fx.TapTogether(chosen, context.Controller);
            var effects = context.Controller.Game?.Services.Effects;
            foreach (var permanent in chosen.OfType<Permanent>())
                if (permanent.IsPresentOnBattlefield)
                    effects?.Register(RuleEffects.CantActivate(permanent, excludesManaAbilities: false, untilEndOfTurn: true));

            return ValueTask.CompletedTask;
        }
    }
}
