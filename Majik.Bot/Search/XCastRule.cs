using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.ValueObjects;

namespace Majik.Bot.Search;

/// <summary>
/// The bot's one rule for a spell with {X} in its cost (CR 107.3, 601.2f):
/// the X it would choose and whether casting it is worth a card. Used by the X
/// prompt (<see cref="BotPlayerAgent"/>), the cast offers the bot considers
/// (<see cref="LegalActionEnumerator"/>) and the score of a cast
/// (<c>PriorityPolicy</c>), so the three cannot disagree.
/// <list type="bullet">
///   <item>The largest X is <see cref="Majik.Core.Costs.CostReduction.LargestAffordableX"/>:
///   the total with X, every tax, reduction and minimum (Trinisphere), that
///   the bot's mana can pay, among the X no "can't cast" effect or permission forbids
///   (<see cref="Majik.Core.Costs.CostReduction.IsXAllowed"/>, CR 601.2e).</item>
///   <item>A spell that says its X must be a certain value to do anything
///   (Disrupting Shoal) takes the largest such X it can pay.</item>
///   <item>A spell whose X does nothing takes X = 0: an instant or sorcery
///   whose definition reads no X (#4000), and a permanent on
///   <see cref="SpellX.PermanentsWhoseXDoesNothing"/>.</item>
///   <item>A permanent whose X sets the mana value it locks (Chalice of the
///   Void) takes <see cref="ManaValueLockX.Choose"/>.</item>
///   <item>A permanent that does nothing at X = 0 is not cast for X = 0: a
///   0-toughness creature that enters with X counters (Walking Ballista,
///   Hangarback Walker) dies, and a lock at 0 locks nothing unless the
///   opponent has shown a mana-value-0 spell. A cast whose cost is not the
///   mana cost (a free cast) is not judged here.</item>
/// </list>
/// </summary>
internal static class XCastRule
{
    /// <summary>Whether <paramref name="card"/>'s printed cost has {X}.</summary>
    public static bool HasX(ICard card) => ManaCost.Parse(card.ManaCost ?? "").HasX;

    /// <summary>The largest X whose total cost the bot can pay now; 0 when none.</summary>
    /// <param name="alternative">The way it is cast; null: the cast in progress's, if any.</param>
    public static int LargestAffordableX(GameContext ctx, Player self, ICard card, IAlternativeCost? alternative = null)
    {
        alternative = WayWithX(ctx, card, alternative);
        var layers = self.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Select(p => p.ActiveEffects).FirstOrDefault(e => e != null);
        // CR 601.2b, f — the costs already announced for the cast in progress.
        var cast = ctx.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Card, card));
        if (ctx.SpellDefinitions?.Invoke(card, self) is { XInManaCost: true } definition
            && Majik.Core.Game.Casting.SharedPaymentX.TryLargest(card, self, ctx, definition, alternative,
                cast?.Additional ?? definition.AdditionalCostsOrEmpty, out var shared, allowAssist: false))
            return shared ?? 0;
        var spend = CastSpend.ForChoosingX(card, self, cast);
        var upTo = Majik.Core.Api.PriorityLegalActions.PotentialMana(self, layers);
        try
        {
            return Majik.Core.Costs.CostReduction.LargestAffordableX(
                card, self, ctx.AllPlayers,
                // #4259 / CR 106.4: only mana this spell may be paid with (Eldrazi
                // Temple's {C}{C} pays no Walking Ballista).
                cost => BotPlayerAgent.CanPay(self, cost, spend), upTo, alternative, cast?.Additional, activePlayer: ctx.ActivePlayer) ?? 0;
        }
        catch (InvalidOperationException) { return 0; }
    }

    /// <summary>The largest X of a spell whose X is, or is also, life paid as it is cast (CR 119.4): never the
    /// last point, which loses the game (CR 704.5a). Where X is paid in life alone the mana bounds nothing.</summary>
    public static int WithinTheLifeToPay(Player self, SpellDefinition? definition, int largest)
    {
        if (definition is null || !PaysXLife(definition)) return largest;
        var spare = Math.Max(0, self.LifeTotal - 1);
        return definition.XInManaCost ? Math.Min(largest, spare) : spare;
    }

    /// <summary>Whether casting the spell pays X life.</summary>
    public static bool PaysXLife(SpellDefinition definition) =>
        definition.AdditionalCostsOrEmpty.OfType<IVariableXAdditionalCost>().Any();

    /// <summary>The X for <paramref name="source"/>, a spell being cast or a permanent whose ability is being
    /// activated: the one call an agent makes for <c>ChooseXAsync</c>.</summary>
    public static int ChooseXFor(GameContext ctx, Player self, ICard source, Func<int>? otherwise = null) =>
        source is Permanent { IsPresentOnBattlefield: true } permanent
            && ReferenceEquals(permanent.Controller, self)
            ? ForActivation(ctx, self, permanent, otherwise)
            : ForSpell(ctx, self, source);

    // Where no rule of the bot's sizes the X, the engine's largest legal one stands: it knows what bounds it beside the
    // mana ("X target artifacts" with only so many to target).
    private static int ForSpell(GameContext ctx, Player self, ICard card) =>
        ctx.SpellDefinitions?.Invoke(card, self) is { HasVariableX: true } definition
            && (AimedByXPolicy.Applies(definition) || AnnouncedTokenPolicy.MakesTokens(definition.Effect)
                || definition.Effect is EffectDef.PlayersDiscard || definition.Effect?.DescribeXGroup() is not null)
            ? ChooseX(ctx, self, card)
            : ctx.SuggestedActivationX ?? ChooseX(ctx, self, card);

    // Untapped sources less what the cost needs beside {X}; each {X} is paid with X (CR 107.3a). The source
    // itself taps for no mana when the cost taps or sacrifices it.
    private static int ForActivation(GameContext ctx, Player self, Permanent source, Func<int>? otherwise = null)
    {
        var ability = source.Abilities.OfType<ActivatedAbility>()
            .FirstOrDefault(a => a.Costs.OfType<ManaCostCost>().Any(m => m.Cost.HasX));
        if (ability is null) return otherwise?.Invoke() ?? ChooseX(ctx, self, source);
        // CR 704.5a — never an X that takes the bot's last life.
        return Majik.Core.Players.Agents.LifeLossRule.CapX(ctx, self, ability, ForAbility(ctx, self, ability, source));
    }

    private static int ForAbility(GameContext ctx, Player self, ActivatedAbility ability, Permanent source)
    {
        if (GroupOf(ability) is { } group) return ChooseSweep(ctx, self, ability, source, group) ?? 0;
        if (XChoice.First(ClientBotPolicies.XChoiceList.Client, new(ctx, self, source, Definition: null, Activation: ability)) is { } batch)
            return batch;
        var costs = ability.Costs.OfType<ManaCostCost>().Where(m => m.Cost.HasX).ToList();
        var available = LegalActionEnumerator.UntappedManaSources(self);
        if (!source.IsTapped && source.Abilities.OfType<IManaAbility>().Any()) available--;
        // The engine's own largest legal X when this is its question.
        var largest = ctx.SuggestedActivationX ?? Math.Max(0, available - costs.Sum(m => m.Cost.CheapestTotal))
            / Math.Max(1, costs.Sum(m => m.Cost.XSymbols));

        // CR 704.5b — never an X that draws the bot out.
        if (ability.Definition is ActivatedAbilityDef { Effect: var drawn } && drawn.DrawsAnnouncedX())
            largest = Math.Max(0, Math.Min(largest, DrawRule.Spare(ctx, self)));
        else if (ctx.SuggestedActivationX is { } suggested) return suggested;

        // Tameshi — aim X at the best reanimation target's mana value.
        if (string.Equals(source.Name, "Tameshi, Reality Architect", StringComparison.Ordinal))
        {
            var best = self.Zones.Graveyard.GetCards()
                .Where(c => c.HasType(CardType.Artifact) || c.HasType(CardType.Enchantment))
                .Select(c => ManaCost.Parse(c.ManaCost).TotalValue)
                .DefaultIfEmpty(0)
                .Max();
            return Math.Min(largest, best);
        }
        return largest;
    }

    /// <summary>False when <paramref name="ability"/> takes a group sized by X and no X it could pay is worth
    /// activating it for.</summary>
    public static bool WorthActivating(GameContext ctx, Player self, ActivatedAbility ability) =>
        AnnouncedTokenPolicy.WorthActivating(ctx, ability) && WorthGroupActivation(ctx, self, ability);

    internal static bool WorthGroupActivation(GameContext ctx, Player self, ActivatedAbility ability) =>
        GroupOf(ability) is not { } group || ability.Source is not Permanent source
        || ChooseSweep(ctx, self, ability, source, group) is not null;

    private static XGroup? GroupOf(ActivatedAbility ability) =>
        ability.Definition is ActivatedAbilityDef { Effect: var effect } ? effect.DescribeXGroup() : null;

    // The largest X is the engine's own, asked before the activation as it is during it: with mana that can't pay for
    // it counted, the ability would be activated for an X that is then out of reach.
    private static int? ChooseSweep(GameContext ctx, Player self, ActivatedAbility ability, Permanent source, XGroup group) =>
        XSweep.Choose(ctx, self, group,
            () => Majik.Core.Players.Agents.LifeLossRule.CapX(ctx, self, ability,
                ctx.SuggestedActivationX ?? ActivationTargetPreview.LargestX(ability, ctx, LegalActionEnumerator.LayersOf(ctx)) ?? 0),
            _ => true, GivenUp(ability, source), of: source);

    // A cost that sacrifices the source takes it from its controller whether or not the group does.
    private static Permanent? GivenUp(ActivatedAbility ability, Permanent source) =>
        ability.Costs.OfType<AdditionalCost>().Any(c => c.CostType == AdditionalCostType.Sacrifice
            && ReferenceEquals(c.Permanent, source)) ? source : null;

    /// <summary>The X the bot chooses when it casts <paramref name="card"/>.</summary>
    /// <param name="alternative">The way it is cast; null: the cast in progress's, if any.</param>
    public static int ChooseX(GameContext ctx, Player self, ICard card, IAlternativeCost? alternative = null)
    {
        var definition = ctx.SpellDefinitions?.Invoke(card, self);
        if (XChoice.First(ClientBotPolicies.XChoiceList.Client, new(ctx, self, card, definition, alternative)) is { } chosen)
            return chosen;
        alternative = WayWithX(ctx, card, alternative);
        bool Allowed(int x) => CostReduction.IsXAllowed(card, self, x, alternative);
        if (XDoesNothing(card, definition)) return 0;
        int Largest() => Majik.Core.Players.Agents.LifeLossRule.CapX(ctx, self, card, definition,
            WithinTheLifeToPay(self, definition, LargestAffordableX(ctx, self, card, alternative)));
        // A group taken off the battlefield: the smallest X that does the job (XSweep); 0, which takes the
        // least, when none does (EmptySpellRule keeps such a cast from being proposed).
        if (definition is { HasVariableX: true } && definition.Effect?.DescribeXGroup() is { } group)
            return XSweep.Choose(ctx, self, group, Largest, Allowed, paysLife: PaysXLife(definition)) ?? 0;
        var largest = Largest();
        // CR 121.4, 704.5b — drawing more than the library holds loses the game.
        if (definition is { Effect: { } drawing } && drawing.DrawsAnnouncedX())
            return DrawRule.ChooseDrawnX(ctx, self, card, definition, largest, Allowed);
        // CR 702.44a. Paying more colorless mana cannot add a sunburst counter.
        if (largest > 0 && card is Permanent permanent && Majik.Core.Combat.CombatAbilities.HasKeyword(permanent, "Sunburst")
            && Allowed(0))
        {
            var spend = Majik.Core.Mana.ManaSpendContext.ForProspectiveCast(card, self);
            if (!Majik.Core.CardData.ColorChoice.ChoosableColors.Any(color => BotPlayerAgent.CanPay(self, ManaCost.OneOf(color), spend)))
                return 0;
        }
        if (ManaValueLockX.IsManaValueLock(card))
            return ManaValueLockX.Choose(ctx, self, largest, Allowed);
        // A spell that says what its X must be to do anything (Disrupting
        // Shoal: the mana value of the spell it counters) takes the largest
        // such X it can pay; with none, the largest, and EmptySpellRule keeps
        // the bot from casting it.
        if (largest > 0 && definition is { HasVariableX: true, WouldChangeSomething: not null }
            && !definition.WouldChange(new SpellEmptinessProbe(ctx, self, largest)))
        {
            for (var x = largest - 1; x >= 0; x--)
            {
                if (definition.WouldChange(new SpellEmptinessProbe(ctx, self, x))
                    && Allowed(x)) return x;
            }
        }
        return largest;
    }

    /// <summary>
    /// Whether casting <paramref name="card"/> for its mana cost now would
    /// waste the card: it is a permanent that does nothing at X = 0 and the X
    /// the bot would choose is 0.
    /// </summary>
    public static bool WastesTheCard(GameContext ctx, Player self, ICard card, IAlternativeCost? alternative = null)
    {
        if (!HasX(card) || !DoesNothingAtZero(ctx, self, card)) return false;
        return ChooseX(ctx, self, card, alternative) == 0;
    }

    // A cost with no {X} takes no choice of X (CR 107.3b), so it sizes none.
    private static IAlternativeCost? WayWithX(GameContext ctx, ICard card, IAlternativeCost? alternative)
    {
        alternative ??= ctx.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Card, card))?.Alternative;
        return alternative is { AlternativeManaCost.HasX: true } ? alternative : null;
    }

    private static bool XDoesNothing(ICard card, SpellDefinition? definition) =>
        SpellX.PermanentsWhoseXDoesNothing.Contains(card.Name)
        || ((card.HasType(CardType.Instant) || card.HasType(CardType.Sorcery))
            && definition is { HasVariableX: false });

    private static bool DoesNothingAtZero(GameContext ctx, Player self, ICard card) =>
        Majik.Core.Players.Agents.CastJudge.WastedAtZero(card)
        || (ManaValueLockX.IsManaValueLock(card) && !ManaValueLockX.OpponentHasShown(ctx, self, 0));
}
