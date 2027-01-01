using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"Exile target creature. If you do, create a Gold token" (CR 608.2c): the token is created only when the target
/// was exiled. The "you may" before it is the frame's own (CR 603.5). The target is the ability's (CR 603.3d).</summary>
internal sealed class ExileThenCreateRow : TriggerInstructionRow
{
    private const string Then = ". If you do, ";

    internal override string Id => "exile-target-then-create";
    internal override bool Joins(EffectDef effect) => false;
    internal override bool Records(EffectDef effect) => effect is EffectDef.IfYouDo { Act.Who: Affected.Target };
    internal override bool MayBeOptional(EffectDef effect) => true;
    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [{ Max: 1 }] && Several(targets, ZoneType.Battlefield);

    internal override bool Matches(EffectDef effect) => effect is EffectDef.IfYouDo
    {
        Act: { Who: Affected.Target, ForLinked: false, UntilSourceLeaves: null },
        Then: EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed, Investigate: false },
    };

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var cut = phrase.Text.IndexOf(Then + "create ", StringComparison.Ordinal);
        if (cut < 0 || session.Read<EffectDef.Exile>(NodeKind.Effect, phrase with { Text = phrase.Text[..cut] }) is not { } exile
            || session.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect,
                phrase with { Text = phrase.Text[(cut + Then.Length)..] }) is not { } token) return null;
        var read = new EffectDef.IfYouDo(exile, token);
        return Matches(read) ? read : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) => Matches(effect)
        && effect is EffectDef.IfYouDo { Act: var act, Then: var then }
            ? renderer.Render(NodeKind.Effect, act) + Then + renderer.Render(NodeKind.Effect, then) : null;
}
