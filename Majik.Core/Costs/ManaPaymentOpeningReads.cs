using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

public sealed partial class ManaPaymentResolver
{
    private static OpeningReads? OpeningReadProof(IReadOnlyList<IReadOnlyList<IManaAbility>> options)
    {
        if (NoGrouping || !options.Any(group => group.Any(a => CanChangeMaterialChoices(a)
                || ManaPaymentState.BaseAbility(a) is ManaAbility { ReadsPaymentState: true })))
            return null;
        var abilities = options.SelectMany(group => group).ToArray();
        var groups = options.Where(group => group.Count != 0 && group[0].Source is ICard)
            .Select(group => new SourceGroup((ICard)group[0].Source, group, 0, false)).ToArray();
        var payer = abilities[0].Controller;
        var victims = abilities.Select(ManaPaymentState.SacrificeOf).OfType<ISacrificeChoiceCost>()
            .Distinct().Select(cost => cost.EligiblePermanents(payer).ToHashSet()).ToArray();
        var departures = PossibleDepartures(groups, victims);
        var material = abilities.Where(CanChangeMaterialChoices).ToArray();
        if (material.Length != 0)
        {
            var filters = material.Select(a => ObjectPayment.MaterialFilter(ManaPaymentState.ChoiceCostOf(a))).ToArray();
            var reads = filters.Aggregate(CharacteristicSet.Controller, (all, filter) => all | (filter?.Reads ?? CharacteristicSet.All));
            if (departures is null || filters.Any(filter => filter is null || ManaRead.InputsOf(filter) != PaymentReadInputs.None)
                || material.Any(a => ManaPaymentState.SacrificeOf(a) is not null)
                    && payer.Game?.Services.Effects.HasSacrificeRestrictions == true
                || !PaymentCharacteristicStability.IsFixed(payer, reads, PaymentReadInputs.All, departures: departures,
                    survivingRowsOnly: true))
                return OpeningReads.WithVaryingMaterial(abilities, departures is null || filters.Contains(null) ? null
                    : MaterialScope.Of(abilities, material, reads, departures, payer), payer);
        }
        return OpeningReads.Prove(abilities, departures, payer);
    }

    private static bool CanChangeMaterialChoices(IManaAbility ability)
    {
        var cost = ManaPaymentState.ChoiceCostOf(ability);
        if (!ObjectPayment.IsMaterial(cost)) return false;
        var filter = ObjectPayment.MaterialFilter(cost);
        return filter is not null && ManaRead.InputsOf(filter) != PaymentReadInputs.None
            || ObjectPayment.HasMaterialEffects(ability.Controller,
                ManaRead.Through(filter?.Reads ?? CharacteristicSet.All), cost is ISacrificeChoiceCost);
    }

    /// <summary>CR 605.3a, 613. Reads whose opening value survives every
    /// cost the search can take. Conditions and output are proved separately;
    /// proving one does not remove any of the activation's costs.</summary>
    internal sealed class OpeningReads
    {
        private readonly Dictionary<ManaRead<bool>, bool> _conditions = [];
        private readonly HashSet<ManaRead<ManaCost>> _outputs = [];
        private readonly Dictionary<PostCostManaRead, ManaCost> _postCostAmounts = [];
        private readonly HashSet<PostCostManaRead> _boundedPostCostOutputs = [];
        internal bool HasClosedConditions => _conditions.ContainsValue(false);
        internal bool StableDepartures { get; private init; }
        internal bool StableLandTypes { get; private init; }
        internal bool MaterialChoicesVary { get; private set; }

        /// <summary>What can change while the material choices vary. Null when that can't be told.</summary>
        internal MaterialScope? Material { get; private set; }

        internal static OpeningReads WithVaryingMaterial(IEnumerable<IManaAbility> abilities, MaterialScope? material, Player payer)
        {
            var reads = material is null ? new OpeningReads() : Prove(abilities, material.Departures, payer);
            reads.MaterialChoicesVary = true;
            reads.Material = material;
            return reads;
        }

        internal bool? Condition(IManaAbility ability) =>
            ManaPaymentState.BaseAbility(ability) is ManaAbility { ConditionRead: { } read }
            && _conditions.TryGetValue(read, out var holds) ? holds : null;

        internal bool FixedOutput(IManaAbility ability) =>
            !ManaPaymentState.HasVariableOutput(ability)
            || ManaPaymentState.BaseAbility(ability) is ManaAbility { OutputRead: { } read } && _outputs.Contains(read)
            || PostCostAmount(ability) is not null;

        internal ManaCost? PostCostAmount(IManaAbility ability) =>
            ManaPaymentState.BaseAbility(ability) is ManaAbility { PostCostOutput: { } output }
                ? _postCostAmounts.GetValueOrDefault(output) : null;

        internal bool BoundsPostCostOutput(IManaAbility ability) =>
            ManaPaymentState.BaseAbility(ability) is ManaAbility { PostCostOutput: { } output }
                && _boundedPostCostOutputs.Contains(output);

        internal bool Varies(IManaAbility ability) =>
            ManaPaymentState.BaseAbility(ability) is ManaAbility { ReadsPaymentState: true } read
            && (ManaPaymentState.HasOpaqueRead(ability) || !FixedOutput(ability)
                || read.ConditionRead is { From: not ManaReadFrom.FixedChoice } condition && !_conditions.ContainsKey(condition));

        internal static OpeningReads Prove(IEnumerable<IManaAbility> abilities,
            IReadOnlySet<ICard>? departures, Player payer)
        {
            var steps = abilities.ToArray();
            if (departures is null || payer.Game is not { } game || game.Services.Triggers.HasManaAdded
                || steps.Any(a => ManaPaymentState.IsOpaque(a) || a.ExtraCost is
                    { Component: not (null or ITapChoiceCost or ISacrificeChoiceCost) }
                    or { Other: not null, Component: null, Energy: 0, DamageToController: 0, SpendsOnlyItsSource: false,
                        PlacedCounter: null, RemovedCounter: null }))
                return new();
            var changes = PaymentReadInputs.Tapped | PaymentReadInputs.UnspentMana;
            if (steps.Any(a => a.ExtraCost is { Life: > 0 } or { DamageToController: > 0 }
                || ManaPaymentState.HasTriggeredDamage(a)))
                changes |= PaymentReadInputs.Life;
            if (steps.Any(a => a.ExtraCost is { PlacedCounter: not null } or { RemovedCounter: not null }))
                changes |= PaymentReadInputs.Counters;
            var counterWrites = steps.Aggregate(CharacteristicSet.None, (writes, ability) =>
                writes | PaymentCharacteristicStability.CounterWrites(ability.ExtraCost?.PlacedCounter)
                    | PaymentCharacteristicStability.CounterWrites(ability.ExtraCost?.RemovedCounter));

            var fixedTypes = PaymentCharacteristicStability.IsFixed(payer,
                CharacteristicSet.Controller | CharacteristicSet.Types | CharacteristicSet.Subtypes,
                changes, exactAbilities: true, haste: true, departures: departures, counterWrites: counterWrites);
            var passiveDepartures = departures.All(card => card is Permanent permanent
                && permanent.Abilities.All(ability => ability is IManaAbility or ITriggeredAbility and not TriggeredManaAbility));
            var stableDeposits = !game.Services.Replacements.Has<ManaAddition>()
                && !game.Services.Effects.ManaTriggerRegistrationMayChange(payer, departures, changes)
                && !DampingSphereCappedManaAbility.AnyDampingSphereOnBattlefield(game.Players);
            var stableDepartures = fixedTypes && passiveDepartures && stableDeposits
                && (!changes.HasFlag(PaymentReadInputs.Life) || !game.Services.Replacements.Has<DamageIntent>());
            var proof = new OpeningReads { StableDepartures = stableDepartures, StableLandTypes = fixedTypes };
            var reflected = fixedTypes && !MayChangeTheLands(steps);
            foreach (var step in steps)
            {
                if (ManaPaymentState.BaseAbility(step) is not ManaAbility ability || step.Source is not Permanent source)
                    continue;
                if (ability.ConditionRead is { } condition && !proof._conditions.ContainsKey(condition)
                    && (condition.BoardSelection is { } selection
                        && FixedSelection(selection, source, ManaPaymentState.CreaturePowerCondition(step) is not null)
                        || reflected && condition.From == ManaReadFrom.CouldProduce
                        || fixedTypes && GrantStays(condition)))
                    proof._conditions.Add(condition, condition.Live());
                if (stableDeposits && ability.OutputRead is { BoardSelection: { } selected } output
                    && FixedSelection(selected, source))
                    proof._outputs.Add(output);
                if (!stableDeposits || ability.PostCostOutput is not { HasFixedInputs: true } postCost
                    || !source.IsPresentOnBattlefield || proof._postCostAmounts.ContainsKey(postCost)
                    || proof._boundedPostCostOutputs.Contains(postCost))
                    continue;

                if (postCost is GreatestManaValueTapOutput greatest)
                {
                    // While no payment can change a surviving commander's mana value or bring a greater one under this
                    // player's control, the opening amount bounds the maximum. With control fixed too, the departure
                    // of a lower candidate, or of one tied with a survivor, cannot change it at all.
                    var stays = Stays(greatest.Characteristics);
                    if (!stays && !(Stays(CharacteristicSet.ManaCost) && greatest.CountsTheGreatestCommander(payer))) continue;
                    proof._boundedPostCostOutputs.Add(postCost);
                    if (stays && greatest.AmountIfUnchanged(payer, departures) is { } countedAmount)
                        proof._postCostAmounts.Add(postCost, countedAmount);
                    continue;
                }

                if (postCost is not PostCostManaOutput alternate) continue;
                var postCostSelection = ManaRead.ControlledSelection(alternate.Filter);
                var staysFixed = FixedSelection(postCostSelection, source, alternate.ChecksMinimumCreaturePower);
                // Losing witnesses gives at most the opening output if their characteristics and control stay fixed.
                if (!staysFixed && !((alternate.ChecksMinimumCreaturePower || alternate.ChecksLandTypes)
                    && alternate.InsteadIncludesBase
                    && PaymentCharacteristicStability.IsFixed(payer, postCostSelection.Reads | CharacteristicSet.Controller,
                        changes, exactAbilities: true, haste: true, departures: departures,
                        payerPowerOnly: alternate.ChecksMinimumCreaturePower, counterWrites: counterWrites)))
                    continue;
                if (postCost.In(ManaPaymentState.Start(payer).WithTap(source)) is not { } amount) continue;
                proof._boundedPostCostOutputs.Add(postCost);
                if (staysFixed) proof._postCostAmounts.Add(postCost, amount);
            }
            return proof;

            // CR 605.3a, 611.3a, 613.1f. The granter can't leave (fixedTypes) and nothing the grant's filter reads can
            // change, so each bearer has the ability until it is itself sacrificed.
            bool GrantStays(ManaRead<bool> condition) => condition.Grant is not null && (condition.Inputs & changes) == 0
                && (condition.Characteristics & ~(CharacteristicSet.Controller | CharacteristicSet.Types
                    | CharacteristicSet.Subtypes)) == CharacteristicSet.None;

            bool Stays(CharacteristicSet reads) =>
                PaymentCharacteristicStability.IsFixed(payer, reads, changes, departures: departures, counterWrites: counterWrites);

            bool FixedSelection(ViewSelector selection, Permanent source, bool payerPowerOnly = false) =>
                PaymentCharacteristicStability.IsFixed(payer, selection.Reads | CharacteristicSet.Controller,
                    changes, exactAbilities: true, haste: true, departures: departures,
                    payerPowerOnly: payerPowerOnly, selection: selection, reader: source, counterWrites: counterWrites);
        }
    }
}
