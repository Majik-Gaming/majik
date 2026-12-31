using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>Place a fixed number of +1/+1 counters. A group is selected as the ability resolves and receives
/// its counters together (CR 122.6, 608.2h). A target is announced, and "this" means the same permanent
/// even when it changes controller (CR 113.7a, 400.7, 603.3d).</summary>
internal sealed class ControlledCreatureGroupCountersRow : TriggerInstructionRow
{
    internal override string Id => "controlled-creature-group-counters";
    internal override InstructionExposure Exposure { get; } =
        // The grammar already reads this record before the trigger consults its host row.
        new(typeof(EffectDef.PutCounters), InstructionHost.Trigger, []);

    internal override bool Records(EffectDef effect) => IsPlacement(effect);
    internal override bool ReservesLegacyRecords => false;
    internal override bool UsesOnlyController => true;
    internal override bool Joins(EffectDef effect) => false;

    // The older source and target rows retain their specific products, including counted and named counters.
    internal override bool Matches(EffectDef effect) =>
        IsPlacement(effect) && effect is EffectDef.PutCounters { Who: Affected.Each }
        && !CounteredCreatureGroupCountersRow.Owns(effect);

    internal override bool MatchesExposed(EffectDef effect) => IsPlacement(effect);

    internal override bool MayBeOptional(EffectDef effect) => IsPlacement(effect);

    internal override TriggerOffer Needs(EffectDef effect)
    {
        if (effect is EffectDef.PutCounters { Who: Affected.ThisObject source }) return Changes(source);
        return effect is EffectDef.PutCounters { Who: Affected.Each { Filter: ZoneSelector group } }
            && !LiveDefinition.NeedsNoSource(group.Filter) ? TriggerOffer.Source : TriggerOffer.None;
    }

    internal override int? TargetSlot(EffectDef effect) =>
        effect is EffectDef.PutCounters { Who: Affected.Target target } ? target.Slot : null;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.PutCounters { Who: Affected.Target }
            ? One(targets, ZoneType.Battlefield) && targets[0] is
            { Min: 1, CountIsX: false, MaximumQuantity: null, Filter: ZoneSelector target }
                && RecipientFilter(target.Filter)
            : base.Takes(effect, targets);

    internal static bool IsPlacement(EffectDef effect) => effect is EffectDef.PutCounters
    {
        Counter: var kind, Count: > 0, IsSupport: false, Who: var who,
    } && kind == CounterType.PlusOnePlusOne && (who is Affected.ThisObject { PrintedReference: not null }
        or Affected.Target { Slot: 0, Distributive: false, JoinedSource: null, NoEach: false }
        || who is Affected.Each { Distributive: true, ManaValue: null, SourceReference: null,
            Filter: ZoneSelector { Zone: ZoneType.Battlefield } group } && RecipientFilter(group.Filter));

    // CR 201.5: a printed name in the group describes other objects. A detached proof needs
    // the same host name for the group reader even when the event calls its source "this creature".
    internal static CardEntity HostFor(string printed, string? self, CardEntity? card = null)
    {
        var host = TriggeredLineFamily.Host(self);
        if (!printed.Contains("+1/+1 counter", StringComparison.Ordinal)) return host;
        var named = printed.IndexOf(" " + AffectedGroupFamily.NamedWords, StringComparison.Ordinal);
        if (named < 0 || AffectedGroupFamily.NamedQualifier(printed[(named + 1)..].TrimEnd('.')) is not { } name)
            return host;
        return card ?? new CardEntity { Name = name, TypeLine = host.TypeLine };
    }

    private static bool RecipientFilter(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: CardType.Creature } => true,
        ObjectFilter.HasCardSubtype subtype => SubtypeClasses.Creatures.Contains(subtype.Subtype),
        ObjectFilter.And and => RecipientFilter(and.A) && Modifier(and.B)
            || Modifier(and.A) && RecipientFilter(and.B),
        ObjectFilter.Or or => RecipientFilter(or.A) && RecipientFilter(or.B),
        _ => false,
    };

    private static bool Modifier(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: CardType.Creature or CardType.Artifact or CardType.Enchantment }
            or ObjectFilter.ControlledByYou or ObjectFilter.NotTheSource
            or ObjectFilter.HasName or ObjectFilter.IsAttackingNow or ObjectFilter.HasColor => true,
        ObjectFilter.HasCardSubtype subtype => SubtypeClasses.Creatures.Contains(subtype.Subtype),
        ObjectFilter.Not when filter == TargetPhraseFamily.Colorless => true,
        ObjectFilter.WithCounters { Kind: var kind, AtLeast: 1 } => kind == CounterType.PlusOnePlusOne,
        ObjectFilter.And and => Modifier(and.A) && Modifier(and.B),
        _ => false,
    };
}
