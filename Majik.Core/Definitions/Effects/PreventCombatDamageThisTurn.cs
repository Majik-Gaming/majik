using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Prevents this turn's combat damage from creatures outside a subtype (CR 510.2, 514.2, 615.1).</summary>
    public sealed record PreventCombatDamageThisTurn(CardSubtype ExceptSubtype) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Protection | BotIntent.CombatTrick;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            writer.Using("Majik.Core.Cards.Types", $"new EffectDef.PreventCombatDamageThisTurn(CardSubtype.{ExceptSubtype})");

        internal override ValueTask Resolve(EffectContext context)
        {
            var bus = ResolvingGame.Replacements(context.Resolution) ?? context.Controller.Game?.Services.Replacements;
            bus?.Register(new PreventAllCombatDamageShield(ExceptSubtype));
            return ValueTask.CompletedTask;
        }
    }
}
