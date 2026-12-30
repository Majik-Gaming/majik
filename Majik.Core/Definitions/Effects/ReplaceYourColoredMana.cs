using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Until cleanup, spells and abilities you control produce the specified color in place of colored mana.
    /// The optional spending permission applies to any mana of that color already in your pool (CR 106.6, 106.7,
    /// 514.2, 609.4b, 614.1a).</summary>
    public sealed record ReplaceYourColoredMana(ManaColor Color, bool SpendAsAny) : EffectDef
    {
        internal override string SourceIn(DefinitionSourceWriter writer) => writer.Using("Majik.Core.ValueObjects",
            $"new EffectDef.ReplaceYourColoredMana(ManaColor.{Color}, {(SpendAsAny ? "true" : "false")})");

        internal override ValueTask Resolve(EffectContext context)
        {
            ResolvingGame.Replacements(context.Resolution)?.Register(
                new ReplaceColoredMana(context.Controller, Color, SpendAsAny));
            return ValueTask.CompletedTask;
        }
    }
}
