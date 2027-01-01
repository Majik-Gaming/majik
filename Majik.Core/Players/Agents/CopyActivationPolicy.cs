using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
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

    // The same combat judgment for a copy that is about to enter: the count, read once for the receiving player, and what
    // the copy would have (CR 707.2, 707.5). An ability, a type or a loss another effect gave the candidate is not copied.
    internal static ICard? BestEntryCopy(ChooseOne<ICard> choice, EntersAsCopyReplacement.ScoredChoices candidates)
    {
        var you = choice.For;
        var effects = you.Game?.Services.Effects;
        var count = candidates.Exceptions.CountedSize is { } size
            ? LiveDefinition.Evaluate(size, new LiveScope(candidates.Entrant, you, effects)) : (int?)null;
        var options = LegendRulePolicy.WorthChoosing(choice.Options, you, choice.Optional, choice.Context.Intent);
        var attacking = ReferenceEquals(you, choice.Context.View?.ActivePlayer);
        var quoted = candidates.Exceptions.AddAbilities.Sum(frame => frame is TriggeredAbilityDef
            { When: TriggerDef.BecomesTarget, Effect: EffectDef.SacrificeSource } ? -1 : 1);
        if (count is not null) return options.OfType<Permanent>().MaxBy(Score);

        // A copy with a printed body can decline a worse creature. Score each visible choice once.
        Permanent? best = null;
        var bestValue = Worth(candidates.Entrant, CopyEffects.CopiableValuesOf(candidates.Entrant).Spec);
        foreach (var option in options.OfType<Permanent>())
        {
            var value = Score(option);
            if (value <= bestValue) continue;
            (best, bestValue) = (option, value);
        }
        return best;

        int Score(Permanent candidate) =>
            Worth(candidate, candidates.Exceptions.ApplyTo(CopyEffects.CopiableValuesOf(candidate).Spec)) + quoted;

        // The entrant's own body and each proposed copy are weighed alike. Flash does nothing on the battlefield.
        int Worth(Permanent of, CopySpec spec)
        {
            var values = spec.Values;
            var keywords = values.Abilities.Count(ability => ability.Def is not AbilityDef.Keyword { Name: "Flash" });
            var defender = values.Abilities.Any(ability => ability.Def is AbilityDef.Keyword { Name: "Defender" });
            var loyalty = values.Types.Contains(CardType.Planeswalker) ? spec.BackFaceLoyalty ?? of.PrintedLoyalty ?? 0 : 0;
            return (values.Types.Contains(CardType.Creature) ? Body() : 0) + loyalty + keywords + CopyEffects.RebindablePrintedAbilities(of).Count;

            int Body()
            {
                if (count is { } counted) return Fighting(counted, counted, defender, attacking);
                // CR 604.3: a printed "*" is read from its own ability, in every zone.
                var defined = spec.DefinedPowerToughness;
                var context = defined is null ? null : CharacteristicContext.ForCopy(of, you);
                return Fighting(defined?.Power?.Invoke(context!) ?? values.Power ?? 0,
                    defined?.Toughness?.Invoke(context!) ?? values.Toughness ?? 0, defender, attacking);
            }
        }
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
