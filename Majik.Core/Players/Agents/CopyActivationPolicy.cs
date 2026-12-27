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
        ability is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.BecomeCopy }, Source: Permanent };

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

    // The same combat judgment for a copy which is about to enter. Read the count once for the receiving
    // player and rank the printed abilities, including entry triggers (CR 707.2, 707.5). Declining gives no copy.
    internal static ICard? BestEntryCopy(ChooseOne<ICard> choice, EntersAsCopyReplacement.CountedChoices candidates)
    {
        var you = choice.For;
        var effects = you.Game?.Services.Effects;
        var count = LiveDefinition.Evaluate(candidates.Size, new LiveScope(candidates.Entrant, you, effects));
        var options = LegendRulePolicy.WorthChoosing(choice.Options, you, choice.Optional, choice.Context.Intent);
        var attacking = ReferenceEquals(you, choice.Context.View?.ActivePlayer);
        var copies = CopyGifts.LatestByBearer(effects);
        HashSet<IAbility> added = new(ReferenceEqualityComparer.Instance);
        foreach (var effect in effects?.RegisteredEffects ?? [])
            if (DefinedEffects.GrantOf(effect) is { IsCopiedValue: false, IsUnderOwnSymbol: false } grant)
                foreach (var bearer in grant.Bearers)
                    added.UnionWith(grant.On(bearer));

        return options.OfType<Permanent>().MaxBy(Score);

        int Score(Permanent candidate)
        {
            if (candidate.IsFaceDown) return Fighting(count, count, defender: false, attacking);
            if (copies.GetValueOrDefault(candidate)?.Copy is { ActiveValues.Spec.Values: var values } copy)
            {
                var keywords = values.Abilities;
                var defender = keywords.Any(ability => ability.Def is AbilityDef.Keyword { Name: "Defender" });
                return Body(values.Types.Contains(CardType.Creature), defender) + keywords.Length
                    + copy.Abilities.Count(ability => ability is not KeywordAbility);
            }

            var hidden = candidate.PrintedAbilitiesOnFace(1 - candidate.UpFaceOrdinal).ToHashSet(ReferenceEqualityComparer.Instance);
            var worth = 0;
            var hasDefender = false;
            foreach (var ability in candidate.AbilitiesOfEveryFace)
            {
                if (added.Contains(ability) || hidden.Contains(ability)) continue;
                if (ability is KeywordAbility { Keyword: "Defender" }) hasDefender = true;
                worth++;
            }
            return Body(CopyEffects.PrintedTypes(candidate).Contains(CardType.Creature), hasDefender) + worth;
        }

        int Body(bool creature, bool defender) => creature ? Fighting(count, count, defender, attacking) : 0;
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
