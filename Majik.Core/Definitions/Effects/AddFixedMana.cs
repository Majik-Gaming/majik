using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 106.3–4. Add a fixed mana payload with the resolving ability's source.</summary>
    internal sealed record AddFixedMana(string Mana, ManaDuration Lasts = ManaDuration.Step) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Ramp;

        internal override IReadOnlyList<ManaCost>? ManaForThisStep(Players.Player caster, ICard spell,
            IReadOnlyList<Players.Player> players) => Lasts == ManaDuration.Step ? [ManaCost.Parse(Mana)] : null;

        internal override string SourceIn(DefinitionSourceWriter writer)
        {
            var duration = Lasts == ManaDuration.Step ? "" : writer.Using("Majik.Core.Mana", $", ManaDuration.{Lasts}");
            return $"new EffectDef.AddFixedMana({DefinitionLiterals.Literal(Mana)}{duration})";
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.Controller.HasLost) return ValueTask.CompletedTask;
            var resolution = context.Resolution;
            return context.Controller.AddManaToPoolAsync(ManaCost.Parse(Mana),
                resolution.ManaSource(context.SourceCard), Lasts, resolution);
        }
    }
}
