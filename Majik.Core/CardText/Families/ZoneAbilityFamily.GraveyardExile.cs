using System.Text.RegularExpressions;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText;

public sealed partial class ZoneAbilityFamily
{
    // CR 113.6, 602.2b. The source moves from its owner's graveyard while paying the activation cost.
    internal static ActivatedAbilityDef? GraveyardExileFrame(string text)
    {
        if (ReadAbility(text) is not { Zone: ZoneType.Graveyard, Label: "" }) return null;
        var grammar = Grammar.Engine.Start();
        return ActivatedFrameFamily.Read(new Phrase(text), grammar, static (body, session) =>
        {
            var words = body with { Text = SliceInfo.Lower(body.Text) };
            return session.Read<EffectDef>(NodeKind.Effect, words)
                ?? (Regex.IsMatch(body.Text + ".", ZoneAbilityEffects.DrawDiscard)
                    ? new DrawDiscardSpellRow().Read(words, session) : null);
        }, fromGraveyard: true) is { } frame && frame.Costs.Contains(CostDef.ExileSelf.FromGraveyard) ? frame : null;
    }

    private static string? GraveyardExileText(ActivatedAbilityDef frame)
    {
        if (!frame.Costs.Contains(CostDef.ExileSelf.FromGraveyard) || frame.SourceParagraph is not null) return null;
        var grammar = Grammar.Engine.Start();
        var line = ActivatedFrameFamily.Render(frame with { ActivatedFrom = null }, grammar, static (effect, renderer) =>
        {
            if (effect is EffectDef.Sequence { Steps: [EffectDef.Draw, ..] })
            {
                var row = new DrawDiscardSpellRow();
                var instruction = new SpellDef(default, effect);
                if (row.Accepts(instruction)) return row.Render(instruction);
            }
            return renderer.Render(NodeKind.Effect, effect);
        });
        return GraveyardExileFrame(line) == frame ? line : null;
    }
}
