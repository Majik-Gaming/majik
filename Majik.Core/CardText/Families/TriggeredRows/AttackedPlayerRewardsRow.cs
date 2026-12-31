using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class AttackedPlayerRewardsRow : TriggerInstructionRow
{
    internal const string Tail = ". Each opponent attacking that player does the same";

    internal override string Id => "attacked-player-rewards";
    internal override bool Records(EffectDef effect) => effect is EffectDef.AttackedPlayerRewards;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.AttackedPlayerRewards reward
        && EffectDef.AttackedPlayerRewards.CanRepeat(reward.Creation);
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.OpponentsAttackingThatPlayer | TriggerOffer.NewToken;
    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.EndsWith(Tail, StringComparison.Ordinal)) return null;
        var body = phrase with { Text = phrase.Text[..^Tail.Length] };
        var creation = (EffectDef?)session.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, body)
            ?? session.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, body)
            ?? (EffectDef?)session.Read<EffectDef.GainLife>(NodeKind.Effect, body)
            ?? (body.Text.StartsWith("you draw ", StringComparison.Ordinal)
                && session.Read<EffectDef.Draw>(NodeKind.Effect, body with { Text = body.Text[4..] }) is { } draw
                    ? draw with { NamesYou = true } : null);
        return creation is not null && EffectDef.AttackedPlayerRewards.CanRepeat(creation) ? new EffectDef.AttackedPlayerRewards(creation) : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        renderer.Render(NodeKind.Effect, ((EffectDef.AttackedPlayerRewards)effect).Creation) is { } creation
            ? creation + Tail : null;
}
