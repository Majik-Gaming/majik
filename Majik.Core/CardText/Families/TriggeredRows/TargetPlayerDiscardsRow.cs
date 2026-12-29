using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The chosen player discards from their own hand as the trigger resolves (CR 603.3d, 608.2b, 701.9a).</summary>
internal sealed class TargetPlayerDiscardsRow : TriggerInstructionRow
{
    private const string Prefix = "target player discards ";
    internal override string Id => "target-player-discards";
    internal override bool Records(EffectDef effect) => Matches(effect);
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.PlayersDiscard { Who: Drawers.Target { Slot: 0 }, UnlessKind: null };
    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var target] && target == TargetSpec.Player();

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var words = phrase.Text[Prefix.Length..];
        var count = words == "a card" ? 1 : words.EndsWith(" cards", StringComparison.Ordinal)
            ? LineText.NumberOf(words[..^" cards".Length]) : 0;
        if (count < 1 || Words(count) != words) return null;
        return new EffectDef.PlayersDiscard(new Drawers.Target(session.DeclareTarget(TargetSpec.Player())), count);
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.PlayersDiscard discard && Words(discard.Count) is { } words ? Prefix + words : null;

    private static string? Words(int count) =>
        count == 1 ? "a card" : LineText.NumberWord(count) is { } word ? word + " cards" : null;
}
