using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 205.3m, 608.2h, 701.20. Looking is optional, then revealing a match is optional independently.</summary>
internal sealed class KinshipRow : TriggerInstructionRow
{
    internal const string Start = "you may look at the top card of your library. If it shares a creature type with this creature, you may reveal it. If you do, ";
    private const string Wheel = "each player discards their hand, then draws four cards";
    private static readonly Drawers.Each Each = new(DamagedPlayers.Each);

    internal override string Id => "kinship";
    internal override bool SaysItsOwnMay => true;
    internal override bool Joins(EffectDef effect) => false;
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Source;

    // The attached object is the source of these triggers (CR 301.5f, 303.4m).
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        trigger is not (TriggerDef.AttachedCreatureHitsAPlayer or TriggerDef.PlayerAttacks { AgainstEnchantedPlayer: true })
        && (trigger is not TriggerDef.ObjectAttacks attack || ObjectAttacksTriggerFamily.AttachedSubject(attack) is null);

    internal override bool Records(EffectDef effect) => effect is EffectDef.RevealTopIf { MayLook: true, SharesCreatureType: true };
    internal override bool Matches(EffectDef effect) => effect is EffectDef.RevealTopIf
        { MayLook: true, SharesCreatureType: true, LookFirst: true, Filter: ObjectFilter.AnyObject,
            Before: null, Otherwise: null, MinimumManaValue: 0, Then: var then } && Allowed(then);

    private static bool Allowed(EffectDef effect) => effect is EffectDef.Mill or EffectDef.LoseLife or EffectDef.GainLife
        or EffectDef.PutCounters or EffectDef.GrantKeywords or EffectDef.ModifyPt or EffectDef.DealDamage
        or EffectDef.PlayersDiscard or EffectDef.CreateCreatureTokens or EffectDef.Sequence;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.StartsWith(Start, StringComparison.Ordinal)
            || phrase.Card is { } card && !TypeLineParser.Parse(card.TypeLine).Types.Contains(CardType.Creature)) return null;
        var payoff = phrase with { Text = phrase.Text[Start.Length..], Referent = Referent.Source, AsStep = true };
        var then = payoff.Text == Wheel
            ? new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.PlayersDiscard(Each, 1, Amount: DiscardAmount.Hand),
                new EffectDef.PlayersDraw(Each, QuantityDef.Of(4))))
            : JoinedInstructionSteps.Trigger.Read(payoff, session);
        return then is not null && session.Targets.Count == 0 && Allowed(then)
            ? new EffectDef.RevealTopIf(ObjectFilter.Any, then, LookFirst: true) { MayLook = true, SharesCreatureType = true }
            : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (!Matches(effect) || effect is not EffectDef.RevealTopIf reveal) return null;
        var words = reveal.Then is EffectDef.Sequence
            { Steps: [EffectDef.PlayersDiscard { Who: Drawers.Each { Group: DamagedPlayers.Each }, Amount: DiscardAmount.Hand },
                EffectDef.PlayersDraw { Who: Drawers.Each { Group: DamagedPlayers.Each }, Count: QuantityDef.Fixed { Value: 4 } }] }
            ? Wheel : JoinedInstructionSteps.Trigger.Render(reveal.Then, renderer);
        return words is null ? null : Start + words;
    }
}
