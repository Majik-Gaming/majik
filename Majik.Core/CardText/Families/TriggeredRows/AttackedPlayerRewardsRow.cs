using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class AttackedPlayerRewardsRow : TriggerInstructionRow
{
    internal const string Tail = ". Each opponent attacking that player does the same";

    internal override string Id => "attacked-player-rewards";
    internal override bool Records(EffectDef effect) => effect is EffectDef.AttackedPlayerRewards;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.AttackedPlayerRewards reward
        && Supports(reward.Creation);
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.OpponentsAttackingThatPlayer | TriggerOffer.NewToken;
    internal override bool Joins(EffectDef effect) => false;

    internal static bool Supports(EffectDef effect) => effect switch
    {
        EffectDef.CreatePredefinedTokens
            { Count: QuantityDef.Fixed { Value: 1 }, Creator: null, ExplicitYou: false, Investigate: false } => true,
        EffectDef.CreateCreatureTokens creature => CreatureTokenEffectFamily.IsFixedSingle(creature),
        _ => false,
    };

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.StartsWith("create ", StringComparison.Ordinal)
            || !phrase.Text.EndsWith(Tail, StringComparison.Ordinal)) return null;
        var body = phrase with { Text = phrase.Text[..^Tail.Length] };
        var creation = (EffectDef?)session.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, body)
            ?? session.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, body);
        return creation is not null && Supports(creation) ? new EffectDef.AttackedPlayerRewards(creation) : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        renderer.Render(NodeKind.Effect, ((EffectDef.AttackedPlayerRewards)effect).Creation) is { } creation
            ? creation + Tail : null;
}
