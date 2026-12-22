using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.SpellTemplates.Templates.Resource;

/// <summary>The spell of "[who] draws N cards": the draw templates build the same <see cref="EffectDef.PlayersDraw"/> a
/// definition holds, so there is one draw instruction for another player.</summary>
internal static class PlayersDrawSpell
{
    /// <param name="ctx">The spell being bound.</param>
    /// <param name="targetWords">"player" or "opponent" for a target of that kind; null for each player.</param>
    /// <param name="number">The printed number of cards, or "x".</param>
    internal static SpellDefinition Bind(SpellBindContext ctx, string? targetWords, string number)
    {
        var isX = number.Equals("x", StringComparison.OrdinalIgnoreCase);
        var count = isX ? QuantityDef.AnnouncedX : QuantityDef.Of(SpellTemplateHelpers.WordToInt(number));
        Seq<TargetSpec> targets = targetWords is null
            ? default
            : Seq.Of(targetWords == "opponent" ? TargetSpec.Opponent() : TargetSpec.Player());
        Drawers who = targetWords is null ? new Drawers.Each(DamagedPlayers.Each) : new Drawers.Target(0);
        var spell = new SpellDef(targets, new EffectDef.PlayersDraw(who, count))
            .ToSpellDefinition(ctx.Card, ctx.Entity.Name, ctx.Entity.ManaCost, builtFor: ctx.Caster);
        // CR 107.3a — X is announced even where the text read is one mode or clause of a card.
        return isX ? spell with { HasVariableX = true } : spell;
    }
}
