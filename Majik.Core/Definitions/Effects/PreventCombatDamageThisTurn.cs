using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Prevents this turn's combat damage, from every creature or from those outside a subtype
    /// (CR 510.2, 514.2, 615.1).</summary>
    public sealed record PreventCombatDamageThisTurn(CardSubtype? ExceptSubtype) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Protection | BotIntent.CombatTrick;
        internal override bool HasInstructionValue => ExceptSubtype is null;
        internal override int ActivationInstructionValue(Game.GameContext game, ICard source, ActivatedAbility activation,
            Func<Permanent, bool>? givesUp) => Players.Agents.InteractionWorth.Fog(game, givesUp);

        // With a subtype excepted it may be cast in the caster's own attack.
        public override CastMoment? DescribeCastMoment() =>
            ExceptSubtype is null ? new(CastNeed.OpposingAttack, null) : null;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            ExceptSubtype is { } subtype
                ? writer.Using("Majik.Core.Cards.Types", $"new EffectDef.PreventCombatDamageThisTurn(CardSubtype.{subtype})")
                : "new EffectDef.PreventCombatDamageThisTurn(null)";

        internal override ValueTask Resolve(EffectContext context)
        {
            var bus = ResolvingGame.Replacements(context.Resolution) ?? context.Controller.Game?.Services.Replacements;
            bus?.Register(ExceptSubtype is { } subtype ? new PreventAllCombatDamageShield(subtype) : new PreventAllCombatDamageShield());
            return ValueTask.CompletedTask;
        }
    }
}
