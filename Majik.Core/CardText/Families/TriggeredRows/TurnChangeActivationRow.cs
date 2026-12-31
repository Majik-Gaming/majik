using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>Turn changes paired with the activated frame. Combat status in a target selector is checked on resolution.
/// The set that changes stays fixed through cleanup (CR 608.2b, 611.2c, 514.2). Older readers keep their frames.</summary>
internal sealed class TurnChangeActivationRow : TurnChangeInstructionRow
{
    internal const string Partition = "turn-change";
    internal override string Id => Partition;
    internal override bool HasTriggerRoute => false;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.ModifyPt), InstructionHost.Activation,
        ["until end of turn, "], "until end of turn", [typeof(EffectDef.GrantKeywords), typeof(EffectDef.Sequence), typeof(EffectDef.WhereX), typeof(EffectDef.GrantQuotedThisTurn)])
    { CountedCandidate = CountedTurnChangeFamily.Candidate };

    internal override InstructionHost JoinedHosts => InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = [" gets ", " gains ", " get ", " gain "];
    internal override bool MatchesJoined(EffectDef effect) => effect is not EffectDef.WhereX
        && TurnChangeRows.Of(effect)?.Who is not Affected.ThisObject { PrintedReference: "it" } && MatchesExposed(effect);

    protected override bool Holds(TurnChange change) => false;
    internal override bool MatchesExposed(EffectDef effect) => TurnChangeRows.Of(effect)?.Who is Affected.Target
        or Affected.Each { ManaValue: null, SourceReference: null } or Affected.ThisObject { PrintedReference: not null }
        or Affected.AttachedHost { Attachment: Attachment.Enchanted, AnyPermanent: false };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        TurnChangeRows.Of(effect)?.Who is Affected.Target
            ? Several(targets, ZoneType.Battlefield) && targets[0] is
                { EachOpponent: false, CountIsX: false, MaximumQuantity: null }
            : targets.Count == 0;

    internal override TriggerOffer Needs(EffectDef effect)
    {
        var who = TurnChangeRows.Of(effect)?.Who;
        var amount = base.Needs(effect);
        if (who?.AsAntecedent == Referent.Source) return amount | Changes(who);
        if (who is Affected.AttachedHost || AffectedGroupFamily.IsAuraGroup(who)) return amount | TriggerOffer.Host;
        return amount | (who is Affected.Each { Filter: ZoneSelector { Filter: var filter } }
            && LiveDefinition.ReadsTheSource(filter) ? TriggerOffer.Source : TriggerOffer.None);
    }

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session)
    {
        var effect = TurnChangeRows.Read(phrase, session);
        var who = effect is null ? null : TurnChangeRows.Of(effect)?.Who;
        return (who is Affected.AttachedHost || AffectedGroupFamily.IsAuraGroup(who))
            && !AffectedAttachedFamily.Offers(phrase.Card, Attachment.Enchanted) ? null : effect;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        TurnChangeRows.Of(effect, anySlot: true) is not null ? TurnChangeRows.RenderWithLeadingDuration(effect, renderer) : null;
}
