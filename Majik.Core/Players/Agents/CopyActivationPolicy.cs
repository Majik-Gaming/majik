using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>
/// When a bot activates "[this] becomes a copy of target X until end of turn", shared by every bot, and what it copies. The
/// copy ends at cleanup, so it is made only where it fights better: before the source can attack, or once the bot is
/// attacked and the source can block, of a creature of the bot's own that does that better than the source now does, and
/// not again while one is on the stack. A second legendary permanent of a name is not made (CR 704.5j), and the source is
/// not tapped for the mana.
/// </summary>
public static class CopyActivationPolicy
{
    /// <summary>Whether this policy judges <paramref name="ability"/>.</summary>
    public static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.BecomeCopy { Lasting: false } }, Source: Permanent };

    /// <summary>False when <paramref name="ability"/> is judged here and is not worth activating now.</summary>
    public static bool WorthActivating(IActivatedAbility ability, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(game);
        if (!Judges(ability)) return true;
        var source = (Permanent)ability.Source;
        if (source.IsTapped || game.Stack.GetAll().Any(o => o is ActivatedAbility pending && ReferenceEquals(pending.Source, source)))
            return false;
        if (Attacks(game) ? source.HasSummoningSickness || !game.CanPrepareForCombat
            : game.CurrentPhase != StepStateType.DeclareAttackers || game.Combat?.AttackedPlayers.Contains(game.Self) != true) return false;
        var effect = ((ActivatedAbilityDef)((ActivatedAbility)ability).Definition!).Effect;
        var now = Fighting(source, game);
        return game.Self.Zones.Battlefield.GetCards().Any(other => !ReferenceEquals(other, source)
                && WorthOfACopy(effect, other, game) > now)
            && PaidBesideItsSource(ability, source, game);
    }

    /// <summary>What a target is worth to the bot as the object to copy, or null for any other effect.</summary>
    public static double? WorthOfACopy(EffectDef? effect, object candidate, GameContext game)
    {
        if (effect is not EffectDef.BecomeCopy { Except: var except } || candidate is not Permanent permanent) return null;
        ArgumentNullException.ThrowIfNull(game);
        if (!ReferenceEquals(permanent.Controller, game.Self)) return -1;
        // CR 704.5j: the copied permanent itself is the first of the name.
        var onlyOneStays = permanent.HasEffectiveSupertype(CardSupertype.Legendary) && except?.Name is null
            && except?.RemoveSupertypes.Contains(CardSupertype.Legendary) != true;
        return onlyOneStays ? -1 : Fighting(permanent, game);
    }

    internal static BotIntent EntryIntent(CopyExceptions except) =>
        except.Name is null && except.RemoveSupertypes?.Contains(CardSupertype.Legendary) != true
            ? BotIntent.EntersAsCopy : BotIntent.None;

    internal static ICard? BestEntryCopy(ChooseOne<ICard> choice, EntersAsCopyReplacement.ScoredChoices candidates)
    {
        var options = LegendRulePolicy.WorthChoosing(choice.Options, choice.For, choice.Optional, choice.Context.Intent);
        return BestCopy(candidates.Entrant, candidates.Line, choice.For, options, candidates.CastX,
            ReferenceEquals(choice.For, choice.Context.View?.ActivePlayer))?.Donor;
    }

    // Forecast the same choice before casting (CR 707.5). Ordinary spells never enumerate copy candidates.
    internal static EntryCopyValue? ProjectEntry(ICard card, Player you, int castX, IAlternativeCost? alternative)
    {
        if (card is not Permanent { Definition.Faces: [var face, ..] } entrant) return null;
        for (var i = 0; i < face.Abilities.Count; i++)
        {
            if (face.Abilities[i] is not EntersAsCopyDef frame) continue;
            var line = frame.ToRule();
            if (!line.IsEnabled(you)) return null;
            var game = you.Game;
            var spent = line.Sources.AtMostManaSpent
                ? CostReduction.TotalCost(card, you, game?.Players, alternative, xValue: castX).CheapestTotal : (int?)null;
            var choices = line.Sources.CandidatesFor(you, card, spent);
            var options = LegendRulePolicy.WorthChoosing(choices, you, optional: true, intent: EntryIntent(line.Except));
            // A copy that dies as it enters is no reason to cast the card.
            return BestCopy(entrant, line, you, options, castX, ReferenceEquals(you, game?.Services.Effects.ActivePlayer))
                is { Value: { Lives: true } value } ? value : null;
        }
        return null;
    }

    internal readonly record struct EntryCopyValue(int Power, int Toughness, int Loyalty, int Abilities, bool Defender, bool Creature)
    {
        // CR 704.5f. A bonus from another permanent isn't counted, for the copy or for the entrant's own body.
        internal bool Lives => !Creature || Toughness > 0;

        /// <summary>Staying on the battlefield counts before anything else: a 0/1 that can't attack is better than a 0/0. Between
        /// equals the tougher one blocks better in the turns to come.</summary>
        internal (bool Lives, int Score, int Toughness) Rank(bool attacking) =>
            (Lives, Fighting(Power, Toughness, Defender, attacking) + Loyalty + Abilities, Toughness);
    }

    private static (Permanent Donor, EntryCopyValue Value)? BestCopy(Permanent entrant, EntersAsCopy line, Player you,
        IReadOnlyList<ICard> options, int castX, bool attacking)
    {
        if (options.Count == 0) return null;
        var except = line.Except;
        var counted = except.CountedSize is { } size
            ? LiveDefinition.Evaluate(size, new LiveScope(entrant, you, you.Game?.Services.Effects)) : (int?)null;
        var quoted = except.AddAbilities.Sum(frame => frame is TriggeredAbilityDef
            { When: TriggerDef.BecomesTarget, Effect: EffectDef.SacrificeSource } ? -1 : 1);
        var xCounters = line.EntryCounters.Any(rider => rider.Amount is QuantityDef.X) ? castX : 0;
        var best = counted is null
            ? Value(entrant, CopyEffects.CopiableValuesOf(entrant).Spec, you).Rank(attacking) : (false, int.MinValue, 0);
        (Permanent, EntryCopyValue)? chosen = null;
        foreach (var option in options)
        {
            if (option is not Permanent donor) continue;
            var value = Value(donor, except.ApplyTo(CopyEffects.CopiableValuesOf(donor).Spec), you, line, counted, xCounters, quoted);
            var rank = value.Rank(attacking);
            if (rank.CompareTo(best) > 0)
            {
                chosen = (donor, value);
                best = rank;
            }
        }
        return chosen;
    }

    private static EntryCopyValue Value(Permanent of, CopySpec spec, Player you, EntersAsCopy? line = null,
        int? counted = null, int xCounters = 0, int quoted = 0)
    {
        var values = spec.Values;
        var abilities = values.Abilities.Count(ability => ability.Def is not AbilityDef.Keyword { Name: "Flash" })
            + CopyEffects.RebindablePrintedAbilities(of).Count + quoted;
        if (line?.CounterIfOwnDonor is not null && ReferenceEquals(of.Controller, you)) abilities++;
        var defender = values.Abilities.Any(ability => ability.Def is AbilityDef.Keyword { Name: "Defender" });
        var loyalty = values.Types.Contains(CardType.Planeswalker)
            ? (spec.BackFaceLoyalty ?? of.PrintedLoyalty ?? 0) + (line?.LoyaltyCounterIfPlaneswalker == true ? 1 : 0)
            : 0;
        if (!values.Types.Contains(CardType.Creature)) return new(0, 0, loyalty, abilities, defender, Creature: false);
        var growth = xCounters + (line?.PlusOneCounterIfCreature == true ? 1 : 0);
        if (line?.CopyDonorCounters == true)
            growth += of.Counters.Count(CounterType.PlusOnePlusOne) - of.Counters.Count(CounterType.MinusOneMinusOne);
        var defined = spec.DefinedPowerToughness;
        var context = defined is null || counted is not null ? null : CharacteristicContext.ForCopy(of, you);
        return new((counted ?? defined?.Power?.Invoke(context!) ?? values.Power ?? 0) + growth,
            (counted ?? defined?.Toughness?.Invoke(context!) ?? values.Toughness ?? 0) + growth, loyalty, abilities, defender, Creature: true);
    }

    /// <summary>Whether <paramref name="source"/> has an ability judged here, so its own mana is the last to pay for it:
    /// tapped, it neither attacks nor blocks.</summary>
    public static bool StaysUntapped(Permanent source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Abilities.OfType<IActivatedAbility>().Any(Judges);
    }

    private static bool PaidBesideItsSource(IActivatedAbility ability, Permanent source, GameContext game)
    {
        var self = game.Self;
        var search = PaymentContext.For(self).Search;
        return ActivationTotal.Possible(Activatable.Of(ability), self, game)
            .Any(total => total.Mana.CheapestTotal == 0 || search.CanAutoPay(self, total.Mana, source, total.Spend));
    }

    private static bool Attacks(GameContext game) => ReferenceEquals(game.Self, game.ActivePlayer);

    // A creature with no power, or with defender, does nothing by attacking.
    private static int Fighting(Permanent permanent, GameContext game)
    {
        if (!permanent.IsEffectivelyCreature()) return 0;
        var power = permanent.GetEffectivePower();
        return Attacks(game) && (power <= 0 || CombatAbilities.HasKeyword(permanent, "Defender")) ? 0
            : CombatWorth(power, permanent.GetEffectiveToughness());
    }

    private static int Fighting(int power, int toughness, bool defender, bool attacking) =>
        attacking && (power <= 0 || defender) ? 0 : CombatWorth(power, toughness);

    private static int CombatWorth(int power, int toughness) => 2 * Math.Max(0, power) + toughness;
}
