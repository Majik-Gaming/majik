using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using LiveGame = Majik.Core.Game.Game;

namespace Majik.Core.Costs;

public sealed partial class ManaPaymentResolver
{
    /// <summary>Tests only: search each token a payment's reads could tell
    /// apart on its own, on the current flow until disposed, and leave every
    /// other grouping as it is, to compare the answers.</summary>
    internal static IDisposable WithoutTokenIdentity()
    {
        var previous = GroupingOff.Value;
        GroupingOff.Value = Ungrouped.EqualTokens;
        return new Restore(() => GroupingOff.Value = previous);
    }

    /// <summary>
    /// CR 601.2g, 605.3a, 613 — which self-sacrificing tokens a payment that
    /// reads the board cannot tell apart. Exchanging two of them leaves every
    /// row and every effect the payment reads as it was, so only how many have
    /// left matters. Each activation still sacrifices one real token and every
    /// later read is judged on the board without it. A doubt keeps a token on
    /// its own: that costs states, never a payment.
    /// </summary>
    private sealed class ExchangeableTokens
    {
        private readonly LiveGame _game;
        private readonly HashSet<ObjectRef> _referredTo;
        private readonly List<TokenIdentity> _kinds = [];

        private ExchangeableTokens(LiveGame game, HashSet<ObjectRef> referredTo) => (_game, _referredTo) = (game, referredTo);

        /// <summary>Null when no two groups could share a key, or when
        /// something on the board might tell equal tokens apart.</summary>
        internal static ExchangeableTokens? On(Player payer, SourceGroup[] groups)
        {
            if (!HasNamesakes(groups) || payer.Game is not { } game) return null;
            foreach (var group in groups)
                foreach (var ability in group.Abilities)
                    if (ManaPaymentState.IsOpaque(ability) || ManaPaymentState.HasOpaqueRead(ability)
                        || ability.ExtraCost is { Component: not (null or ITapChoiceCost or ISacrificeChoiceCost) }
                        || ManaPaymentState.BaseAbility(ability) is ManaAbility { PostCostOutput: { } output }
                            && !output.Filter.CanProjectMana)
                        return null;
            return DescribesEveryEffect(game) ? new(game, ObjectsReferredTo(game)) : null;
        }

        // Asked first, of every ordered payment, so it allocates nothing.
        private static bool HasNamesakes(SourceGroup[] groups)
        {
            for (var i = 0; i < groups.Length; i++)
            {
                if (!SacrificesItselfOnly(groups[i])) continue;
                for (var j = i + 1; j < groups.Length; j++)
                    if (string.Equals(groups[i].Source.Name, groups[j].Source.Name, StringComparison.Ordinal)
                        && SacrificesItselfOnly(groups[j])) return true;
            }
            return false;
        }

        private static bool SacrificesItselfOnly(SourceGroup group)
        {
            if (group.Repeated || group.Source is not Permanent { IsToken: true }) return false;
            for (var i = 0; i < group.Abilities.Count; i++)
                if (!group.Abilities[i].CostSacrificesOnlyItsSource) return false;
            return true;
        }

        /// <summary>The number of the kind of <paramref name="group"/>'s token,
        /// or null when it stays on its own.</summary>
        internal int? KeyOf(SourceGroup group)
        {
            if (!SacrificesItselfOnly(group) || group.Source is not Permanent token
                || _referredTo.Contains(token.Ref) || !IsUnmarked(token)) return null;
            // CR 613.1f. Which grant gave each ability, in the order the abilities
            // are searched; null for one the token has itself.
            var grants = new TapGrant?[group.Abilities.Count];
            for (var i = 0; i < grants.Length; i++)
            {
                if (ManaPaymentState.BaseAbility(group.Abilities[i]) is not ManaAbility { PostCostOutput: null } mana)
                    return null;
                if (mana.ConditionRead is { } condition)
                {
                    if ((grants[i] = condition.Grant) is null) return null;
                }
                // The amount now does not show how it is read. The same
                // predefined token (CR 111.10) has the same abilities.
                else if (mana.ReadsPaymentState && token.PrintedBuild is null) return null;
            }
            var layers = _game.Services.Effects;
            // CR 613.1f. Keywords are compared through the layers below, and the
            // granted tap abilities by their grants above. Another granted
            // ability could be told apart by which object gave it.
            if (token.Abilities.Any(ability => ability is not (IManaAbility or KeywordAbility))
                || layers.GrantedAbilityObjects(token)?.Any(ability => ability is not KeywordAbility
                    && !group.Abilities.Any(searched => ReferenceEquals(ManaPaymentState.BaseAbility(searched), ability)
                        && ability is ManaAbility { ConditionRead.Grant: not null })) == true)
                return null;
            var row = LegacyBoard.PaymentRow(token, group.Abilities[0].Controller, layers);
            if (row.Printed.Abilities.Any(ability => ability.Def is not AbilityDef.Keyword)) return null;
            var identity = new TokenIdentity(row, layers.Compute(token), token.PrintedBuild,
                token.LiveState.HasSummoningSickness, grants);
            var kind = _kinds.FindIndex(identity.SameAs);
            if (kind >= 0) return kind;
            _kinds.Add(identity);
            return _kinds.Count - 1;
        }

        private bool IsUnmarked(Permanent token) => token.IsPresentOnBattlefield && token.HasUnmarkedObject
            && token is { PowerToughnessModifier: null, CharacteristicPowerToughness: null, ClassState: null }
            && !CombatStatus.IsAttackingOrBlocking(token) && !token.IsBlocked()
            && !_game.Commanders.IsCommander(token) && token.CardsExiledWithThis.Count == 0
            && !_game.Players.Any(player => player.Ring?.IsRingBearer(token) == true);

        /// <summary><see cref="PoolIsUnread"/>, asked without a token to
        /// compare; false when an effect's reads are not described.</summary>
        internal static bool NothingReadsThePool(LiveGame game, SourceGroup[] groups, OpeningReads? openingReads) =>
            DescribesEveryEffect(game) && new ExchangeableTokens(game, []).PoolIsUnread(groups, openingReads);

        /// <summary>
        /// CR 106.4 — whether no activation of <paramref name="groups"/> and no
        /// effect can ask what mana is in the pool, so that spare mana pays
        /// generic costs only whatever its color. An output that may vary for
        /// another reason, or is only known to be at least some amount, still
        /// keeps the colors apart.
        /// </summary>
        internal bool PoolIsUnread(SourceGroup[] groups, OpeningReads? openingReads)
        {
            foreach (var group in groups)
                foreach (var ability in group.Abilities)
                {
                    if (ManaPaymentState.BaseAbility(ability) is not ManaAbility mana) return false;
                    if (((mana.ConditionRead?.Inputs ?? PaymentReadInputs.None)
                            & PaymentReadInputs.UnspentMana) != 0
                        || mana.OutputRead is { From: not ManaReadFrom.FixedChoice } output
                            && (output.BoardSelection is null || (output.Inputs & PaymentReadInputs.UnspentMana) != 0)
                        || mana.PostCostOutput is not null && openingReads?.PostCostAmount(ability) is null)
                        return false;
                }
            foreach (var effect in _game.Services.Effects.RegisteredEffects)
                if (((effect as IDefinedEffect)?.Def ?? effect.PaymentFootprint)?.ManaRead.ReadsPool == true
                    || ReadsPool(effect.PaymentRead)) return false;
            return !Permanents(_game).Any(card => ReadsPool(card.PowerToughnessModifier?.PaymentRead)
                || ReadsPool(card.CharacteristicPowerToughness?.PaymentRead)
                || card.CharacteristicPowerToughness?.SourceIndependentCount is { Selector: ViewSelector counted } && ReadsPoolOf(counted));

            static bool ReadsPool(PaymentCharacteristicRead? read) => read is not null
                && ((read.Inputs & PaymentReadInputs.UnspentMana) != 0 || read.Objects is { } objects && ReadsPoolOf(objects));

            static bool ReadsPoolOf(ViewSelector objects) => objects switch
            {
                ZoneSelector zone => (ManaRead.InputsOf(zone.Filter) & PaymentReadInputs.UnspentMana) != 0,
                SourceSelector source => (ManaRead.InputsOf(source.Filter) & PaymentReadInputs.UnspentMana) != 0,
                AttachedToSelector attached => (ManaRead.InputsOf(attached.Filter) & PaymentReadInputs.UnspentMana) != 0,
                _ => true,
            };
        }

        // CR 603, 608.2h, 611.2, 614 — a spell, ability or effect that names one
        // object still means that object after an equal one has left.
        internal static HashSet<ObjectRef> ObjectsReferredTo(LiveGame game)
        {
            var services = game.Services;
            var objects = services.Stack.GetAll().Cast<object>().Concat(services.Triggers.WaitingOrDelayed)
                .Concat(services.Effects.RegisteredEffects).OfType<IHoldsObjects>()
                .SelectMany(holder => holder.HeldObjects).ToHashSet();
            foreach (var effect in services.Effects.RegisteredEffects)
            {
                Add(effect.Source);
                Add((effect as StaticAbilityEffect)?.StaticSource);
                Add((effect as IDefinedEffect)?.Anchor);
                Add(effect.PaymentRecipient);
                Add(effect.RequiredAbility?.Card);
                foreach (var tracked in (effect as DefinedEffect)?.Condition?.Objects ?? []) Add(tracked);
            }
            foreach (var trigger in services.Triggers.Registered) Add(trigger.Source);
            foreach (var replacement in services.Replacements.All)
            {
                Add(services.Replacements.MadeFor(replacement));
                Add((replacement as IReplacementEffect)?.EntryAbilitySource);
            }
            foreach (var permanent in Permanents(game))
            {
                if (permanent.ChoicesMade?.Creature is { } chosen) objects.Add(chosen);
                foreach (var goad in permanent.ExistingPermanentState?.ConditionalGoads ?? [])
                    foreach (var tracked in goad.Duration.Objects) Add(tracked);
            }
            return objects;

            void Add(object? card)
            {
                if (card is Card named) objects.Add(named.Ref);
            }
        }

        private static IEnumerable<Permanent> Permanents(LiveGame game) =>
            game.Players.SelectMany(player => player.Zones.Battlefield.CardsView).OfType<Permanent>();

        // CR 613. An effect whose inputs are only known to its own code could
        // read which token is there, not just how many.
        private static bool DescribesEveryEffect(LiveGame game)
        {
            foreach (var effect in game.Services.Effects.RegisteredEffects)
            {
                if (!PaymentCharacteristicStability.CouldApply(effect, departures: null)) continue;
                if (((effect as IDefinedEffect)?.Def ?? effect.PaymentFootprint) is not { } definition
                    || PaymentCharacteristicStability.HasOpaqueInputs(effect)
                    || !Describes(effect.PaymentRead) || !Describes(definition)) return false;
            }
            foreach (var card in Permanents(game))
            {
                if (card.PowerToughnessModifier is { } modifier && (modifier.PaymentRead is null || !Describes(modifier.PaymentRead)))
                    return false;
                if (card.CharacteristicPowerToughness is not { } defined) continue;
                if (defined.SourceIndependentCount is { } count ? !Describes(count)
                    : defined.Formula is { } formula ? !Describes(formula.Power) || !Describes(formula.Toughness)
                    : defined.PaymentRead is null || !Describes(defined.PaymentRead)) return false;
            }
            return true;
        }

        private static bool Describes(PaymentCharacteristicRead? read) => read?.Objects is null or { CanProjectMana: true };

        private static bool Describes(ContinuousEffectDef definition) => definition.Affects.CanProjectMana
            && definition.Parts.All(part => part is not (LayerPart.Opaque or LayerPart.Text)
                && (ManaCharacteristics.FormulaOf(part) is not { } formula
                    || Describes(formula.Power) && Describes(formula.Toughness))
                && PaymentCharacteristicStability.StaticAbilitiesOf(part).All(ability => Describes(ability.Effect)));

        private static bool Describes(Quantity? quantity) => quantity switch
        {
            null or Quantity.Constant or Quantity.UnspentMana or Quantity.LifeOfYou
                or Quantity.GreatestCommanderManaValueOfYou or Quantity.SourceCounterCount or Quantity.BandedByCounters => true,
            Quantity.CountOf(var objects) => objects.CanProjectMana,
            Quantity.CardTypesOf(var objects) => objects.CanProjectMana,
            Quantity.DistinctOf distinct => distinct.Selector.CanProjectMana,
            Quantity.GreatestPowerOf(var objects) => objects.CanProjectMana,
            Quantity.GreatestManaValueOf(var objects) => objects.CanProjectMana,
            Quantity.TotalManaValueOf(var objects) => objects.CanProjectMana,
            Quantity.Sum(var first, var second) => Describes(first) && Describes(second),
            Quantity.Negated(var inner) => Describes(inner),
            Quantity.AtLeastZero(var inner) => Describes(inner),
            Quantity.Product(var each, _) => Describes(each),
            Quantity.BasicLandTypesOf(var objects) => objects.CanProjectMana,
            _ => false,
        };
    }

    /// <summary>CR 109.3, 613, 707.2 — what a token is, except for which object
    /// it is and when it entered. The row holds its values before any effect:
    /// two tokens that look alike only because of an effect stop doing so when
    /// that effect's source leaves.</summary>
    private sealed record TokenIdentity(BoardObject Row, PermanentCharacteristics Now, object? Build, bool SummoningSick,
        TapGrant?[] Grants)
    {
        internal bool SameAs(TokenIdentity other)
        {
            var row = other.Row with { Ref = Row.Ref, Timestamp = Row.Timestamp, Printed = Row.Printed,
                Counters = Row.Counters, BlockedAttackers = Row.BlockedAttackers };
            return SummoningSick == other.SummoningSick && ReferenceEquals(Build, other.Build)
                && Grants.AsSpan().SequenceEqual(other.Grants)
                && Row.Counters.IsEmpty && other.Row.Counters.IsEmpty
                && Row.BlockedAttackers.IsEmpty && other.Row.BlockedAttackers.IsEmpty
                && Row.Equals(row) && Row.Printed.SameAs(other.Row.Printed)
                && Now.Names.SameAs(other.Now.Names) && Now.ManaCost == other.Now.ManaCost
                && Now.Types.SetEquals(other.Now.Types) && Now.Subtypes.SetEquals(other.Now.Subtypes)
                && Now.Supertypes.SetEquals(other.Now.Supertypes) && Now.Colors.SetEquals(other.Now.Colors)
                && Now.Keywords.ToHashSet().SetEquals(other.Now.Keywords)
                && (Now as CreatureCharacteristics)?.Power == (other.Now as CreatureCharacteristics)?.Power
                && (Now as CreatureCharacteristics)?.Toughness == (other.Now as CreatureCharacteristics)?.Toughness;
        }
    }
}
