using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>
/// #4219 — the bots' one rule for graveyard hate: an activated ability whose
/// only effect exiles cards from graveyards (marked
/// <see cref="ActivatedAbility.ExilesGraveyardCards"/>: Relic of Progenitus,
/// Tormod's Crypt, Nihil Spellbomb, Soul-Guide Lantern, Faerie Macabre,
/// Scavenger Grounds, Sentinel Totem) is held until there is a graveyard threat
/// to answer. Spent with nothing to answer, the card is gone for a draw at
/// best, and it is not there when the reanimation spell comes. Used where the
/// bots' activations are offered (<c>LegalActionEnumerator.ForPriority</c>),
/// so the heuristic bot under every set of weights and the search bot follow
/// it alike.
/// <para>A graveyard threat, against <c>self</c>:</para>
/// <list type="bullet">
///   <item>an opponent's spell or ability on the stack that, resolved now,
///   would move a card out of a graveyard (anywhere but exile): a reanimation
///   spell, Living End, a persist or undying trigger. Seen by resolving it in
///   a copy of the game (<see cref="Majik.Core.Simulation.StackDryRun"/>), not
///   from its wording;</item>
///   <item>a card in an opponent's graveyard with an ability that works there:
///   flashback (printed or granted, CR 702.34), escape (CR 702.138), a granted
///   graveyard cast, an ability activated from the graveyard (unearth,
///   embalm, scavenge: CR 602.1, 113.6), or a triggered ability that triggers
///   from the graveyard (Bloodghast, Arclight Phoenix, Vengevine, Narcomoeba);</item>
///   <item>a creature card in an opponent's graveyard worth reanimating
///   (mana value or power 5 or more).</item>
/// </list>
/// </summary>
public static class GraveyardHateActivationPolicy
{
    /// <summary>The smallest mana value or power of a creature card treated as a reanimation target.</summary>
    public const int ReanimationTargetSize = 5;

    /// <summary>Whether <paramref name="ability"/> is graveyard hate (its only effect exiles graveyard cards).</summary>
    public static bool IsGraveyardHate(IActivatedAbility ability) =>
        ability is ActivatedAbility { ExilesGraveyardCards: true };

    /// <summary>Whether this policy judges <paramref name="ability"/>: graveyard hate that gives up no permanent its
    /// controller chooses. <see cref="CreatureSacrificeActivationPolicy"/> weighs the rest, by <see cref="ThreatValue"/>.</summary>
    public static bool Judges(IActivatedAbility ability) =>
        IsGraveyardHate(ability) && !ability.Costs.OfType<Majik.Core.Costs.ISacrificeChoiceCost>().Any();

    /// <summary>Whether <paramref name="self"/> should activate <paramref name="ability"/>
    /// now. Abilities this policy does not judge return true.</summary>
    public static bool WorthActivating(IActivatedAbility ability, Player self, IReadOnlyList<Player> players, Majik.Core.Stack.Stack stack) =>
        !Judges(ability) || ThreatExists(self, players, stack);

    internal static bool WorthActivating(IActivatedAbility ability, Player self, GameContext game)
    {
        if (!Judges(ability)) return true;
        if (ExileIsThePrice(ability, self, game)) return true;
        if (ability is ActivatedAbility { Definition: ActivatedAbilityDef { Targets: [var target] } }
            && !TargetEvaluator.Candidates(target, game, new TargetChooser(self, ability.Source)).Any(candidate => candidate switch
            {
                ICard { Owner: { } owner } => CardData.ContextOpponents.AreOpposed(self, owner),
                Player player => CardData.ContextOpponents.AreOpposed(self, player)
                    && player.Zones.Graveyard.CardsView.Any(card => card is not Permanent { IsToken: true }),
                _ => false,
            }))
            return false;
        return ThreatExists(self, game.AllPlayers, game.Stack);
    }

    /// <summary>Whether the ability now makes a creature token (Necrogenesis, Cemetery Reaper, Selesnya Eulogist) or the counter
    /// another ability of its source spends (Conversion Chamber) out of a card its controller can spare: an opponent's, or one
    /// of its own that does nothing from the graveyard. That is the point and the card its price, so no threat is needed. One
    /// counter is enough: the next activation spends it.</summary>
    internal static bool ExileIsThePrice(IActivatedAbility ability, Player self, GameContext game) =>
        ability is ActivatedAbility
        {
            Definition: ActivatedAbilityDef { Effect: EffectDef.Instructions { Steps: var steps }, Targets: [var target] },
        }
        && steps.Any(step => step is EffectDef.CreateCreatureTokens
            || step is EffectDef.PutCounters { Who: Affected.ThisObject, Counter: var kind } && LacksForAnotherAbility(ability.Source, kind)
            || step is EffectDef.KeywordAction { Action: KeywordActionKind.Populate } && Keywords.PopulateAction.CreatureTokensOf(self).Any())
        && TargetEvaluator.Candidates(target, game, new TargetChooser(self, ability.Source)).Any(candidate =>
            candidate is ICard { Owner: { } owner } card
            && (CardData.ContextOpponents.AreOpposed(self, owner) || !UsableFromGraveyard(card)));

    private static bool LacksForAnotherAbility(object? source, Counters.CounterType kind) =>
        source is Permanent permanent && permanent.EffectiveAbilities.OfType<ActivatedAbility>()
            .Select(other => other.Definition).OfType<ActivatedAbilityDef>().SelectMany(other => other.Costs)
            .OfType<CostDef.RemoveCounters>().Any(price => price.Counter == kind && permanent.Counters.Count(kind) < price.Count);

    /// <summary>Whether a graveyard threat to <paramref name="self"/> exists (see the type's rules).</summary>
    public static bool ThreatExists(Player self, IReadOnlyList<Player> players, Majik.Core.Stack.Stack stack)
    {
        ArgumentNullException.ThrowIfNull(self);
        foreach (var p in players)
        {
            if (!CardData.ContextOpponents.AreOpposed(self, p)) continue;
            foreach (var card in p.Zones.Graveyard.GetCards())
                if (UsableFromGraveyard(card)) return true;
        }
        foreach (var entry in stack.GetAll())
        {
            if (!CardData.ContextOpponents.AreOpposed(self, entry.Controller)) continue;
            if (Majik.Core.Simulation.StackDryRun.MovesACardOutOfAGraveyard(entry, players)) return true;
        }
        return false;
    }

    /// <summary>What exiling every graveyard takes from <paramref name="self"/>'s opponents, in
    /// <see cref="SacrificeTradePolicy.Value"/> points: each card <see cref="UsableFromGraveyard"/>, and the best
    /// other card in the graveyard of a player whose object on the stack would move one out of it.</summary>
    internal static int ThreatValue(Player self, IReadOnlyList<Player> players, Majik.Core.Stack.Stack? stack)
    {
        ArgumentNullException.ThrowIfNull(self);
        var total = 0;
        foreach (var opponent in players)
        {
            if (!CardData.ContextOpponents.AreOpposed(self, opponent)) continue;
            var other = 0;
            foreach (var card in opponent.Zones.Graveyard.GetCards())
                if (UsableFromGraveyard(card)) total += SacrificeTradePolicy.CardValue(card);
                else other = Math.Max(other, SacrificeTradePolicy.CardValue(card));
            if (other > 0 && stack?.GetAll().Any(entry => ReferenceEquals(entry.Controller, opponent)
                    && Majik.Core.Simulation.StackDryRun.MovesACardOutOfAGraveyard(entry, players)) == true)
                total += other;
        }
        return total;
    }

    /// <summary>Whether <paramref name="card"/> has an ability that works from
    /// the graveyard, or is a creature worth reanimating.</summary>
    public static bool UsableFromGraveyard(ICard card) => HasGraveyardAbility(card)
        || CurrentCharacteristics.HasType(card, Cards.Types.CardType.Creature)
            && (Rules.SpellManaValue.Of(card) >= ReanimationTargetSize
                || (card is Permanent printed && printed.CardPowerAndToughness()?.Power >= ReanimationTargetSize));

    internal static bool HasGraveyardAbility(ICard card)
    {
        if (card is Card c)
        {
            if (c.PrintedFlashback is not null || c.RuntimeFlashbackCost is not null || c.PrintedHarmonize is not null) return true;
            if (c.PrintedEscape is not null || c.PrintedGraveyardCastCost is not null) return true;
            if (c.RuntimeGraveyardCastCost is not null || c.RuntimeGraveyardNonOwnerCastAllowedCaster is not null) return true;
            if (EscapeAltCostProbe.DefaultLookup(card) is not null) return true;
            foreach (var ability in c.Abilities)
            {
                if (ability is IActivatedAbility activated && ActivationZone.Of(activated) == ZoneType.Graveyard) return true;
                if (ability is TriggeredAbility triggered && triggered.ActiveZones.Contains(ZoneType.Graveyard)) return true;
            }
        }
        return false;
    }
}
