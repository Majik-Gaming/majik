using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Costs;

public sealed partial class ManaPaymentResolver
{
    /// <summary>
    /// CR 601.2g, 605.3a, 613. What a payment can change when a sacrifice can end or begin an effect on the
    /// permanents a later cost may choose. <see cref="Changing"/> are the only permanents whose characteristics can
    /// differ from the opening ones; <see cref="Departures"/> is every permanent a cost could take, those included.
    /// The rest of the board keeps the bounds and the grouping of an ordinary payment, so one stolen creature does
    /// not make the search tell every land apart.
    /// </summary>
    internal sealed class MaterialScope
    {
        private const CharacteristicSet Identity = CharacteristicSet.Controller | CharacteristicSet.Types
            | CharacteristicSet.Subtypes | CharacteristicSet.Supertypes;
        private readonly Player _payer;
        private readonly CharacteristicSet _reads;
        private readonly PaymentReadInputs _changes;
        private IReadOnlySet<ICard>? _inert;
        private bool? _triggersStay;

        private MaterialScope(Player payer, CharacteristicSet reads, PaymentReadInputs changes,
            IReadOnlySet<ICard> changing, IReadOnlySet<ICard> departures) =>
            (_payer, _reads, _changes, Changing, Departures) = (payer, reads, changes, changing, departures);

        internal IReadOnlySet<ICard> Changing { get; }
        internal IReadOnlySet<ICard> Departures { get; }

        /// <summary>Whether tapping for mana alone leaves every choice as it is, so that those taps can be decided first.</summary>
        internal bool TapsKeepChoices => PaymentCharacteristicStability.IsFixed(_payer, _reads,
            PaymentCharacteristicStability.TapChanges, exactAbilities: true, haste: true);

        // A departure that gives or takes a triggered mana ability can tell any two later activations apart (CR 605.1b).
        private bool TriggersStay => _triggersStay ??= PaymentCharacteristicStability.IsFixed(_payer, CharacteristicSet.None,
            _changes, departures: Departures, manaTriggers: true, localManaGrantsMayChange: true);

        /// <summary>The departures that change no other permanent. Two of them with the same uses are interchangeable.</summary>
        internal IReadOnlySet<ICard> Inert => _inert ??= Departures.Where(card => !Changing.Contains(card) && TriggersStay
                && PaymentCharacteristicStability.IsFixed(_payer, _reads, _changes, exactAbilities: true, haste: true,
                    departures: new HashSet<ICard>(ReferenceEqualityComparer.Instance) { card }, manaTriggers: true,
                    localManaGrantsMayChange: true))
            .ToHashSet<ICard>(ReferenceEqualityComparer.Instance);

        internal static MaterialScope? Of(IReadOnlyCollection<IManaAbility> abilities, IReadOnlyCollection<IManaAbility> material,
            CharacteristicSet reads, IReadOnlySet<ICard> departures, Player payer)
        {
            var sacrifices = material.Any(ability => ManaPaymentState.SacrificeOf(ability) is not null);
            if (sacrifices && payer.Game?.Services.Effects.HasSacrificeRestrictions == true
                || material.Any(ability => ObjectPayment.MaterialFilter(ManaPaymentState.ChoiceCostOf(ability)) is not { } filter
                    || ManaRead.InputsOf(filter) != PaymentReadInputs.None))
                return null;
            var changes = PaymentCharacteristicStability.TapChanges;
            if (abilities.Any(ability => ability.ExtraCost is { Life: > 0 } or { DamageToController: > 0 }
                    || ManaPaymentState.HasTriggeredDamage(ability)))
                changes |= PaymentReadInputs.Life;
            if (abilities.Any(ability => ability.ExtraCost is { PlacedCounter: not null } or { RemovedCounter: not null }))
                changes |= PaymentReadInputs.Counters;

            reads |= Identity;
            // A permanent that becomes a legal choice can be sacrificed too, and its own departure can change more.
            var leaving = departures.ToHashSet<ICard>(ReferenceEqualityComparer.Instance);
            while (true)
            {
                var changing = new HashSet<ICard>(ReferenceEqualityComparer.Instance);
                if (!PaymentCharacteristicStability.IsFixed(payer, reads, changes, exactAbilities: true, haste: true,
                        departures: leaving, localManaGrantsMayChange: true, changing: changing))
                    return null;
                var known = leaving.Count;
                if (sacrifices) leaving.UnionWith(changing);
                if (leaving.Count == known) return new(payer, reads, changes, changing, leaving);
            }
        }
    }
}
