using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Create a tapped 1/1 red Officer creature token" after a permanent becomes a target (CR 110.5b, 111.3).
/// The older death proof of the triggered line reads the same token, and its game checks that it enters tapped. After
/// another event the line stays unread.</summary>
internal sealed class TappedTokenAfterTargetRow : TriggerInstructionRow
{
    private const string Create = "create a tapped ";

    internal override string Id => "tapped-token-after-target";

    /// <summary>The one tapped token this row reads and the definition writer spells. It is not part of
    /// <see cref="CreatureTokenEffectFamily.CanWrite"/>, which the readers outside triggered lines ask.</summary>
    internal static bool IsTappedToken(EffectDef.CreateCreatureTokens token) => token is
        { EntersTapped: true, Count: QuantityDef.Fixed { Value: 1 }, TappedAndAttacking: false, Abilities.Count: 0 }
        && CreatureTokenEffectFamily.CanWrite(token with { EntersTapped = false });

    /// <summary>The event outside the product whose games play the token: a source's own death.</summary>
    internal static bool IsPlayedAfter(TriggerDef trigger) => trigger is TriggerDef.DiesSelf;

    internal override bool Records(EffectDef effect) =>
        effect is EffectDef.CreateCreatureTokens token && IsTappedToken(token);

    internal override bool Matches(EffectDef effect) => Records(effect);

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.NoLandToken;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        trigger is TriggerDef.BecomesTarget;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.StartsWith(Create, StringComparison.Ordinal)
        && session.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect,
            new Phrase("create a " + phrase.Text[Create.Length..], phrase.Card)) is
            { Count: QuantityDef.Fixed { Value: 1 }, EntersTapped: false, TappedAndAttacking: false, Abilities.Count: 0 } token
            ? token with { EntersTapped = true } : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        Records(effect) && effect is EffectDef.CreateCreatureTokens token
            ? Create + renderer.Render(NodeKind.Effect, token with { EntersTapped = false })["create a ".Length..] : null;

    internal override bool Joins(EffectDef effect) => false;
}
