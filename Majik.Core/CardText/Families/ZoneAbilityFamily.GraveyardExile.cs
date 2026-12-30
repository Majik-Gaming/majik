using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText;

public sealed partial class ZoneAbilityFamily
{
    // CR 113.6, 602.2b. The source moves from its owner's graveyard while paying the activation cost.
    private static ActivatedAbilityDef? GraveyardExileFrame(string text)
    {
        if (ReadAbility(text) is not { Zone: ZoneType.Graveyard, Label: "" }) return null;
        var grammar = Grammar.Engine.Start();
        return ActivatedFrameFamily.Read(new Phrase(text), grammar, static (body, session) =>
            session.Read<EffectDef>(NodeKind.Effect, body with { Text = SliceInfo.Lower(body.Text) }), fromGraveyard: true)
            is { } frame && frame.Costs.Contains(CostDef.ExileSelf.FromGraveyard) ? frame : null;
    }

    private static string? GraveyardExileText(ActivatedAbilityDef frame)
    {
        if (!frame.Costs.Contains(CostDef.ExileSelf.FromGraveyard) || frame.SourceParagraph is not null) return null;
        var grammar = Grammar.Engine.Start();
        var line = ActivatedFrameFamily.Render(frame with { ActivatedFrom = null }, grammar,
            static (effect, renderer) => renderer.Render(NodeKind.Effect, effect));
        return GraveyardExileFrame(line) == frame ? line : null;
    }
}
