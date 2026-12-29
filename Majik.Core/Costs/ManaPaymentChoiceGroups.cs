using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

public sealed partial class ManaPaymentResolver
{
    /// <summary>
    /// CR 601.2g, 605.3a. The first eligible member represents a class for
    /// each activation or choice. The state still holds the exact cards, so
    /// the returned plan uses the same order that chose the representative.
    /// </summary>
    private static Dictionary<ICard, int>? GroupChoiceResources(SourceGroup[] groups, ManaPool opening,
        Player payer, ManaSpendContext? spend, OpeningReads? reads, IReadOnlySet<ICard>? departures,
        HashSet<object?> reserved, bool groupSensitive, MaterialScope? material = null)
    {
        if (NoGrouping || groupSensitive || departures is null || payer.Game is not { } game
            || !game.Services.Triggers.ManaBonusesBoundedByProduction || game.Services.Replacements.Has<ManaAddition>()
            || DampingSphereCappedManaAbility.AnyDampingSphereOnBattlefield(game.Players))
            return null;

        var abilities = groups.SelectMany(group => group.Abilities).ToArray();
        if (abilities.Any(ability => ManaPaymentState.IsOpaque(ability) || ManaPaymentState.HasOpaqueRead(ability)
            || ManaPaymentState.HasTriggeredDamage(ability)
            || ability.ExtraCost is { PlacedCounter: not null } or { RemovedCounter: not null }
            || ability.ExtraCost is { Other: not null, Component: null, Energy: 0, DamageToController: 0, Life: 0,
                SpendsOnlyItsSource: false }
            || !HasComparableRead(ability, reads)))
            return null;

        // A named grant can leave. It remains a singleton, and the other
        // bearers must agree on which grant controls each of their options.
        // Other changes to control, types, abilities or haste can distinguish
        // the bearers as the activation sequence advances.
        const CharacteristicSet characteristics = CharacteristicSet.Controller | CharacteristicSet.Types
            | CharacteristicSet.Subtypes | CharacteristicSet.Supertypes;
        var changes = PaymentCharacteristicStability.TapChanges;
        if (abilities.Any(ability => ability.ExtraCost is { Life: > 0 } or { DamageToController: > 0 }))
            changes |= PaymentReadInputs.Life;
        if (!PaymentCharacteristicStability.IsFixed(payer, characteristics, changes,
                exactAbilities: true, haste: true, departures: departures, manaTriggers: true, localManaGrantsMayChange: true))
            return null;

        // Each choice contributes one bit, even if two choices both take
        // creatures. Reads from the spell itself and named choices stay exact.
        var choiceSteps = abilities.Where(ability => ManaPaymentState.SacrificeOf(ability) is not null
                || ability.ExtraCost?.Component is not null)
            .DistinctBy(ability => (ability.Source, ManaPaymentState.SacrificeOf(ability) ?? (object?)ability.ExtraCost?.Component));
        var choices = new List<HashSet<ICard>>();
        foreach (var ability in choiceSteps)
        {
            var existing = ManaPaymentState.CardChoiceOf(ability, payer);
            if (existing is null || existing.GroupSelection?.HasGroupConditions == true) return null;
            choices.Add(existing.Eligible.ToHashSet<ICard>(ReferenceEqualityComparer.Instance));
        }
        if (choices.Count == 0 && !abilities.Any(ability => ability.ExtraCost is { SpendsOnlyItsSource: true }))
            return null;

        var targets = spend?.Spell?.Targets.Select(target => (target as Target)?.TargetObject ?? target).OfType<ICard>().ToHashSet();
        var referred = ExchangeableTokens.ObjectsReferredTo(game);
        var granters = abilities.Select(ManaPaymentState.BaseAbility).OfType<ManaAbility>()
            .Select(ability => ability.ConditionRead?.Grant?.Granter).OfType<Permanent>().ToHashSet();
        var reflects = abilities.Any(ReadsReflected);
        var restrictions = RestrictionsOf(abilities, opening);
        var riders = new List<ManaRider>();
        var grantKinds = new List<TapGrant>();
        var keys = new Dictionary<string, List<ICard>>(StringComparer.Ordinal);
        var producers = groups.ToDictionary(group => group.Source);
        foreach (var card in producers.Keys.Concat(choices.SelectMany(choice => choice)).Distinct())
        {
            if (reserved.Contains(card) || targets?.Contains(card) == true || ReferenceEquals(spend?.AbilitySource, card)
                || material is not null && (material.Changing.Contains(card)
                    || material.Departures.Contains(card) && !departures.Contains(card))
                || card is not Card known || referred.Contains(known.Ref) || !known.HasUnmarkedObject)
                continue;
            if (card is Permanent permanent && (reflects && CurrentCharacteristics.HasType(permanent, CardType.Land)
                || permanent.AttachedTo is not null || permanent.CardsExiledWithThis.Count != 0
                || granters.Contains(permanent) || game.Commanders.IsCommander(permanent)
                || permanent.Abilities.Any(ability => ability is not (IManaAbility or KeywordAbility))))
                continue;
            var key = card is Permanent { IsTapped: true } ? "t:" : "u:";
            if (producers.TryGetValue(card, out var group))
            {
                if (group.Required != 0 || group.Repeated || !group.Abilities.All(ComparableTap)
                    || Signature(group, restrictions, riders, anyName: true, compareTreasure: true) is not { } output)
                    continue;
                key += output;
                foreach (var ability in group.Abilities)
                {
                    if (ManaPaymentState.BaseAbility(ability) is not ManaAbility { ConditionRead.Grant: { } grant })
                    {
                        key += ":-";
                        continue;
                    }
                    var index = grantKinds.IndexOf(grant);
                    if (index < 0)
                    {
                        index = grantKinds.Count;
                        grantKinds.Add(grant);
                    }
                    key += $":{index}";
                }
            }
            key += "|" + string.Concat(choices.Select(choice => choice.Contains(card) ? '1' : '0'));
            if (!keys.TryGetValue(key, out var members)) keys.Add(key, members = []);
            members.Add(card);
        }

        var classes = new Dictionary<ICard, int>();
        var kind = 0;
        foreach (var members in keys.Values.Where(members => members.Count > 1))
        {
            foreach (var card in members) classes.Add(card, kind);
            kind++;
        }
        return classes.Count == 0 ? null : classes;

        bool ComparableTap(IManaAbility ability) => ability.ExtraCost is not { SpendsOnlyItsSource: true }
            && IsGroupable(ability, reads, sacrificesSource: false, byIdentity: true)
            && (ManaPaymentState.BaseAbility(ability) is not ManaAbility { ConditionRead: not null }
                || reads?.Condition(ability) == true
                || ManaPaymentState.BaseAbility(ability) is ManaAbility { ConditionRead.Grant: not null });
    }

    private static bool HasComparableRead(IManaAbility ability, OpeningReads? reads)
    {
        if (ManaPaymentState.BaseAbility(ability) is not ManaAbility mana) return false;
        if (ManaPaymentState.HasVariableOutput(ability) && reads?.FixedOutput(ability) != true) return false;
        return mana.ConditionRead is null or { From: ManaReadFrom.CouldProduce or ManaReadFrom.FixedChoice }
            || reads?.Condition(ability) is not null
            || mana.ConditionRead is { Grant: not null, Inputs: PaymentReadInputs.None } grant
                && (grant.Characteristics & ~(CharacteristicSet.Types | CharacteristicSet.Subtypes | CharacteristicSet.Controller)) == 0;
    }
}
