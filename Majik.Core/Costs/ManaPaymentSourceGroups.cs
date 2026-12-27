using System.Text;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>
/// #6467 — sources nothing tells apart, searched as a group: the search in
/// order tries one untapped member and keys the tapped ones by how many there
/// are (CR 601.2g, 605.3a). Members give the same continuations, and the first
/// in the search's order is the one tried, so the payment found is the one a
/// search over each of them finds.
/// </summary>
public sealed partial class ManaPaymentResolver
{
    /// <summary>
    /// The group of each source in <paramref name="groups"/> that shares one;
    /// a source with no entry is on its own. Two share one when they have the
    /// same name (or interchangeable granted taps), are used the same number of times, and have the same
    /// abilities in the same order: cost, and the mana each makes with its
    /// triggers and replacements applied, including its source when different
    /// from the activated permanent; and the same restricted mana may pay
    /// an ability of theirs (CR 106.6). None another cost chooses, takes or
    /// names (<paramref name="chosenFromElsewhere"/>). A self-sacrificing token
    /// can share a group when the search has proved that no remaining read
    /// distinguishes which token left, or when <paramref name="tokens"/> finds
    /// it equal to the other in all a read could ask. The selected step always has its
    /// original source and its own activation payment.
    /// </summary>
    private static Dictionary<ICard, int> GroupAlike(SourceGroup[] groups, ManaPool opening,
        HashSet<object?> chosenFromElsewhere, OpeningReads? openingReads, bool exchangeDepartures,
        ExchangeableTokens? tokens, bool stableTaps, out bool byIdentity)
    {
        byIdentity = false;
        var alike = new Dictionary<ICard, int>();
        if (groups.Length < 2 || NoGrouping) return alike;
        var candidates = groups.Where(group => !group.Repeated && !chosenFromElsewhere.Contains(group.Source)
            && (group.Abilities.All(a => IsGroupable(a, openingReads, sacrificesSource: false))
                || (exchangeDepartures || tokens is not null) && group.Source is Permanent { IsToken: true }
                    && group.Abilities.All(a => IsGroupable(a, openingReads, sacrificesSource: true, byIdentity: !exchangeDepartures)))).ToArray();
        if (candidates.Length < 2) return alike;
        var grants = stableTaps ? GrantedTapKeys(candidates) : null;
        var keys = candidates.Select(group => (Group: group,
                Key: grants is not null && grants.TryGetValue(group.Source, out var grant) ? (true, grant) : (false, group.Source.Name)))
            .GroupBy(candidate => candidate.Key).Where(kind => kind.Skip(1).Any()).SelectMany(kind => kind).ToArray();
        if (keys.Length == 0) return alike;

        var restrictions = RestrictionsOf(groups.SelectMany(g => g.Abilities), opening);
        var riders = new List<ManaRider>();
        var ids = new Dictionary<(bool Granted, string Kind, string Signature), int>();
        var members = new Dictionary<int, List<ICard>>();
        var identified = new HashSet<ICard>(ReferenceEqualityComparer.Instance);
        foreach (var (group, (granted, kind)) in keys)
        {
            if (Signature(group, restrictions, riders) is not { } signature) continue;
            if (!exchangeDepartures && group.Abilities.Any(ability => ability.CostSacrificesOnlyItsSource))
            {
                if (tokens?.KeyOf(group) is not { } tokenKind) continue;
                signature = $"{signature}|k{tokenKind}";
                identified.Add(group.Source);
            }
            var key = (granted, kind, signature);
            if (!ids.TryGetValue(key, out var id)) ids.Add(key, id = ids.Count);
            if (!members.TryGetValue(id, out var sources)) members.Add(id, sources = []);
            sources.Add(group.Source);
        }
        foreach (var (id, sources) in members)
        {
            if (sources.Count < 2) continue;
            byIdentity |= identified.Contains(sources[0]);
            foreach (var source in sources) alike.Add(source, id);
        }
        return alike;
    }

    // CR 601.2g, 605.3a. A fixed grant can make interchangeable sources out
    // of different cards. Matching the outputs alone would overlook what the
    // taps cost in combat (508, 509), convoke (702.51), crew (702.122) or station
    // (702.184), and a regular tap trigger may see the actual permanent (603.2).
    private static Dictionary<ICard, string> GrantedTapKeys(SourceGroup[] candidates)
    {
        var keys = new Dictionary<ICard, string>();
        var payer = candidates[0].Abilities[0].Controller;
        if (payer.Game is not { } game) return keys;
        var granted = candidates.Where(group => group.Source is Permanent && group.Abilities.All(ability =>
            ability.ExtraCost is null && ManaPaymentState.BaseAbility(ability) is ManaAbility { ConditionRead.Grant: not null })).ToArray();
        if (granted.Length < 2 || game.Services.Triggers.Registered.Any(trigger =>
                trigger.Condition.EventType.IsAssignableFrom(typeof(PermanentTappedEvent)))
            || !PaymentCharacteristicStability.IsFixed(payer, CharacteristicSet.All, PaymentCharacteristicStability.TapChanges,
                exactAbilities: true, haste: true))
            return keys;

        var referred = ExchangeableTokens.ObjectsReferredTo(game);
        var layers = game.Services.Effects;
        var definitions = new Dictionary<AbilityDef, int>(ReferenceEqualityComparer.Instance);
        foreach (var group in granted)
        {
            var creature = (Permanent)group.Source;
            if (!creature.HasUnmarkedObject || referred.Contains(creature.Ref)
                || !ReferenceEquals(creature.Owner, payer) || creature.IsAttackingOrBlocking() || creature.IsBlocked()
                || game.Commanders.IsCommander(creature) || payer.Ring?.IsRingBearer(creature) == true
                || creature.Abilities.Any(OtherAbility) || layers.GrantedAbilityObjects(creature)?.Any(OtherAbility) == true
                || layers.Compute(creature) is not CreatureCharacteristics row)
                continue;

            var key = new StringBuilder().Append(CreatureRank(creature, payer, layers)).Append('|')
                .Append(creature.HasSummoningSickness).Append('|').Append(creature.IsToken).Append('|')
                .Append(row.Power).Append('/').Append(row.Toughness).Append('|')
                .AppendJoin(',', row.Colors.Order()).Append('|').AppendJoin(',', row.Types.Order()).Append('|')
                .AppendJoin(',', row.Subtypes.Order()).Append('|').AppendJoin(',', row.Supertypes.Order()).Append('|')
                .AppendJoin(',', row.Keywords.Order(StringComparer.Ordinal)).Append('|').AppendJoin(',', row.KeywordValues.Order());
            foreach (var ability in group.Abilities)
            {
                var grant = ((ManaAbility)ManaPaymentState.BaseAbility(ability)).ConditionRead!.Grant!.Value.Granted;
                if (!definitions.TryGetValue(grant, out var index)) definitions.Add(grant, index = definitions.Count);
                key.Append('|').Append(index);
            }
            keys.Add(creature, key.ToString());

            bool OtherAbility(IAbility ability) => ability is not KeywordAbility
                && !group.Abilities.Any(step => ReferenceEquals(ManaPaymentState.BaseAbility(step), ability));
        }
        return keys;
    }

    // A feeder need not be groupable to distinguish two filters. Include
    // its declared restriction even when it currently projects zero units.
    private static List<SpendRestriction> RestrictionsOf(IEnumerable<IManaAbility> feeders, ManaPool opening) =>
        opening.Units.Select(u => u.Restriction)
            .Concat(feeders.SelectMany(ProjectedManaAbility.UnitsOf).Select(u => u.Restriction))
            .Concat(feeders.Where(ManaPaymentState.HasVariableOutput).Select(a => ManaPaymentState.BaseAbility(a).SpendRestriction))
            .OfType<SpendRestriction>().Distinct().ToList();

    // A token matched by identity may read what changes: its equal reads the same.
    private static bool IsGroupable(IManaAbility ability, OpeningReads? openingReads, bool sacrificesSource, bool byIdentity = false) =>
        (sacrificesSource ? ability.CostSacrificesOnlyItsSource : ability.TapsAsCost && !ability.CostSacrificesOrDiscards)
        && ability.CostSacrificesOnlyItsSource == sacrificesSource
        && !ManaPaymentState.IsOpaque(ability)
        && (byIdentity || !ManaPaymentState.HasVariableOutput(ability) || openingReads?.FixedOutput(ability) == true)
        && !ManaPaymentState.HasOpaqueRead(ability)
        && (byIdentity || ManaPaymentState.BaseAbility(ability) is not ManaAbility { ConditionRead: not null }
            || openingReads?.Condition(ability) == true)
        && ManaPaymentState.BaseAbility(ability) is not ManaAbility { OnceEachTurnLine: not null }
        // WithEffect also declares an ExtraCost. A further effect is not
        // interchangeable with a plain tap, even for identical output.
        && ability.ExtraCost is null or
            { Component: null, PlacedCounter: null, RemovedCounter: null, SacrificesWhenEmpty: false, Opaque: false }
            and ({ Mana: not null } or { Life: > 0 } or { DamageToController: > 0 } or { Energy: > 0 })
        && ability is not ProjectedManaAbility { ActivationPayment: not null }
        && ability is not ProjectedManaAbility { CostObjects: not null };

    // Null when a choice the activation makes is another object's (a trigger's).
    // Not whether the mana is from a Treasure: nothing the search asks reads it
    // (CR 106.3), and the step taken keeps its own units.
    private static string? Signature(SourceGroup group, List<SpendRestriction> restrictions, List<ManaRider> riders)
    {
        var key = new StringBuilder().Append(group.Required);
        var spend = ManaSpendContext.ForAbilityCost(group.Source);
        foreach (var restriction in restrictions) key.Append(spend.Permits(restriction) ? '1' : '0');
        foreach (var ability in group.Abilities)
        {
            var price = ability.ExtraCost;
            var projected = ability as ProjectedManaAbility;
            var own = projected is null ? default : ManaUnit.SourceOf(ManaPaymentState.BaseAbility(ability));
            key.Append('|').Append(ability.TapsAsCost ? 't' : '-').Append(ability.CostSacrificesOnlyItsSource ? 's' : '-')
                .Append(price?.Mana?.ToBraceString()).Append(',').Append(price?.Life ?? 0)
                .Append(',').Append(price?.DamageToController ?? 0).Append(',').Append(price?.Energy ?? 0).Append(':');
            foreach (var unit in ProjectedManaAbility.UnitsOf(ability))
            {
                key.Append((int)unit.Color).Append(unit.Snow ? 's' : '.').Append((int)unit.Lasts)
                    .Append('r').Append(unit.Restriction is null ? -1 : restrictions.IndexOf(unit.Restriction)).Append('t');
                var rider = -1;
                if (unit.Rider is not null && (rider = riders.IndexOf(unit.Rider)) < 0)
                {
                    rider = riders.Count;
                    riders.Add(unit.Rider);
                }
                key.Append(rider);
                if (projected is not null && unit.Source != own)
                    key.Append($"@{unit.Source.CardId:N}/{unit.Source.Incarnation}");
                key.Append(';');
            }
            if (projected is null) continue;
            if (projected.Bundle.DamageSources is { Count: > 0 } sources)
                foreach (var source in sources) key.Append('d').Append(source.Ref.CardId.ToString("N"));
            foreach (var choice in projected.Bundle.Choices)
            {
                if (choice.Source != own) return null;
                key.Append('c').Append(choice.Output.ToBraceString()).Append(choice.ReplacementOrder).Append(choice.Chooser.Id);
            }
        }
        return key.ToString();
    }

    private enum Ungrouped { Nothing, EqualTokens, Everything }

    private static readonly AsyncLocal<Ungrouped> GroupingOff = new();

    private static bool NoGrouping => GroupingOff.Value == Ungrouped.Everything;

    /// <summary>Tests only: search each source and each unit of mana on its
    /// own, with no bound on the net, on the current flow until disposed, to
    /// compare the answers.</summary>
    internal static IDisposable WithoutGrouping()
    {
        var previous = GroupingOff.Value;
        GroupingOff.Value = Ungrouped.Everything;
        return new Restore(() => GroupingOff.Value = previous);
    }

    /// <summary>
    /// The mana types the search's state keeps apart in the pool, in the order
    /// of <see cref="ManaTypes"/>: those the cost or a price names. Other
    /// unrestricted mana pays generic only (CR 107.4b), so only how much there
    /// is matters, as <see cref="PlainClass"/> counts it.
    /// </summary>
    private static bool[] KeptApart(ManaCost cost, IEnumerable<ManaCost> prices)
    {
        var apart = NamedTypes(cost, prices);
        var pips = new ManaCounts(cost.White, cost.Blue, cost.Black, cost.Red, cost.Green, cost.Colorless);
        for (var i = 0; i < ManaTypes.Length; i++) apart[i] |= pips[ManaTypes[i]] > 0;
        return apart;
    }

    /// <summary>
    /// The most mana <paramref name="options"/> can leave the payer with beyond
    /// what floats, each source used once: the most each makes over its price.
    /// Mana this payment may not spend counts too: it can pay a price.
    /// </summary>
    private static int MostNet(IReadOnlyList<IReadOnlyList<IManaAbility>> options)
    {
        var total = 0;
        foreach (var group in options)
        {
            var most = 0;
            foreach (var ability in group)
                most = Math.Max(most, ProjectedManaAbility.UnitsOf(ability).Count - (ability.ExtraCost?.Mana?.CheapestTotal ?? 0));
            total += most;
        }
        return total;
    }
}
