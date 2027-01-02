using System.Text.RegularExpressions;
using Majik.Bot.Evaluation;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Rules;
using Majik.Core.StateMachine;

namespace Majik.Bot.Heuristic;

/// <summary>
/// Closed-form EV projection for activating a single
/// <see cref="IActivatedAbility"/>. Mirrors the
/// <see cref="PriorityPolicy.ProjectCastDelta"/> shape — pure
/// <see cref="BoardEval"/>-delta math, no engine mutation — so the
/// activated-ability candidate can be argmax'd alongside cast / play-land
/// candidates.
///
/// <para>The projection weighs two halves:</para>
/// <list type="bullet">
///   <item><b>Cost side</b> (always negative): pay-life burns LifeDelta;
///   sacrificing a creature loses BoardPower / Toughness; tapping the
///   source on a creature loses Tempo (it can't attack this turn). Mana
///   costs are NOT subtracted here — the priority loop already treats
///   spent mana as fungible inside a single window (the BoardEval
///   ManaSources term is "lands in play", not "untapped mana").</item>
///   <item><b>Effect side</b>: sniff the effect <see cref="IEffect.Description"/>
///   strings for intent verbs ("destroy", "damage", "draw", "+1/+1",
///   "create token", "gain N life", "counter target") and map each to a
///   BoardEval component delta scaled by the same archetype weights used
///   everywhere else. Without a hit, defaults to a small positive Tempo
///   bump so a free / mana-only activation still beats Pass when nothing
///   else is competing for the slot.</item>
/// </list>
///
/// <para><b>Phase awareness.</b> Pump-style activations (counters, "gets
/// +X/+X") only score their full BoardPower delta when combat is upcoming
/// or in progress — pumping a creature in our post-combat main is wasted
/// tempo. Removal / burn / draw don't care about phase.</para>
///
/// <para>The bot's outer pump-loop is responsible for "fired once per
/// turn" memo, not this scorer — projection is a pure function of state.</para>
/// </summary>
public static class ActivatedAbilityPolicy
{
    /// <summary>Projected BoardEval delta if this activation resolves
    /// successfully. May be negative (cost outweighs benefit) — the
    /// outer argmax will pass on negative-delta activations.</summary>
    public static double ProjectActivateDelta(
        IActivatedAbility ability,
        GameContext ctx,
        Player self,
        ArchetypeWeights weights)
    {
        if (BorrowedCreaturePolicy.ActivationGain(ability, ctx) is { } control)
            return weights.HandSize * Math.Max(0, control) / CreatureSacrificeActivationPolicy.PointsPerCard;
        if (SkipTurnWorth.WorthPumping(ability, ctx) is { } lethal)
            return lethal ? weights.BoardPower * 10 : 0;
        if (DeclarationRequirementActivation.Worth(ctx, ability) is { } declaration)
            return declaration ? weights.BoardPower * 1.5 + CostDelta(ability, self, weights) : 0;
        if (SharedActivation.Worth(ability, ctx) is { } shared)
            return shared ? weights.HandSize + weights.Tempo : 0;

        // CR 702.49 — ninjutsu swaps an unblocked attacker for the card in
        // hand; the generic cost/effect split reads neither side of the swap.
        if (Majik.Core.Keywords.Ninjutsu.IsNinjutsu(ability))
        {
            return NinjutsuDelta(ability, self, weights);
        }

        // CR 602 + CR 701.23 — land-fetch shape special case. The generic
        // cost/effect split below mis-scores a fetchland crack: CostDelta
        // charges a FULL -ManaSources for sacrificing the land source, but
        // the fetched land replaces it on the battlefield — the sacrifice is
        // mana-NEUTRAL, and the crack adds deck thinning + colour fixing on
        // top. Left to the generic math the delta is always negative
        // (-ManaSources - LifeDelta + tiny effect bump), so the bot played
        // fetches and then never cracked them — effectively one fewer land
        // every game. Score the shape directly instead.
        if (FetchLandCostAndTypes(ability) is { } fetch)
        {
            return LandFetchDelta(self, fetch.Types, fetch.Life, weights);
        }

        // A power, toughness or keyword change until end of turn: judged whole by the shared policy,
        // costs included.
        if (TurnChangePolicy.Judges(ability))
        {
            return TurnChangePolicy.WorthActivating(ability, ctx)
                ? weights.BoardPower * 1.5
                : -(weights.ManaSources + weights.KeyCardInPlay);
        }

        // One the shared policy only times, such as a land that becomes a creature for a turn.
        if (!TurnChangePolicy.WorthActivating(ability, ctx)) return 0;

        // A copy until cleanup: judged whole by the shared policy.
        if (CopyActivationPolicy.Judges(ability))
        {
            return CopyActivationPolicy.WorthActivating(ability, ctx)
                ? weights.BoardPower * 1.5
                : -(weights.ManaSources + weights.KeyCardInPlay);
        }

        // Phasing out a permanent of its own that is about to be lost, or a creature it fights.
        if (PhaseOutPolicy.Judges(ability))
        {
            return PhaseOutPolicy.WorthActivating((ActivatedAbility)ability, ctx)
                ? weights.BoardPower * 1.5
                : -(weights.ManaSources + weights.KeyCardInPlay);
        }

        if (SpellCopyPolicy.IsNextCastCopyActivation(ability))
            return CastJudge.WorthActivatingNextCastCopy(ability, ctx)
                ? weights.HandSize + weights.Tempo
                : 0;

        // A group destroyed or exiled: judged whole by the shared policy, costs included.
        if (GroupRemovalPolicy.Judges(ability))
        {
            return GroupRemovalPolicy.WorthActivating(ability, ctx)
                ? weights.BoardPower * 1.5
                : -(weights.ManaSources + weights.KeyCardInPlay);
        }

        // A named marker put on a target: judged whole by the shared policy, costs included.
        if (NamedCounterTargetPolicy.Worth(ability, ctx) is { } marked)
            return marked ? weights.Tempo : 0;

        if (LifeGainRiderPolicy.GainPreventedBy(ability, ctx) is { } prevented)
            return prevented == 0 ? 0 : prevented * weights.LifeDelta + CostDelta(ability, self, weights);

        // The temporary entrant supplies its own attack or other immediate effect.
        if (ability is ActivatedAbility
            {
                Definition: ActivatedAbilityDef
                {
                    Effect: EffectDef.HandEntryWithEndStep { Delayed: EntrantAtNextEndStep.Sacrifice },
                },
            } handEntry)
            return handEntry.WouldChangeAnythingNow(ctx) ? weights.Tempo + CostDelta(ability, self, weights) : 0;

        if (ability is ActivatedAbility
            {
                Definition: ActivatedAbilityDef { Effect: EffectDef.PutOwnedCommander { Destination: Majik.Core.Zones.ZoneType.Hand } },
            } commanderMove)
            return commanderMove.WouldChangeAnythingNow(ctx) ? weights.HandSize + weights.Tempo : 0;

        if (DrawThenHandEntryActivationPolicy.Worth(ability, ctx) is { } drawThenLand)
            return drawThenLand ? weights.HandSize + weights.Tempo : 0;

        if (ability is ActivatedAbility { Source: ICard card, Definition: ActivatedAbilityDef { Effect: EffectDef.MillThenTake take } frame })
        {
            if (MillHandPolicy.Holds(ctx, card, take)) return 0;
            // Cash in an artifact whose only remaining use is this sacrifice. A creature or land still affects the board.
            if (card is Permanent source && CurrentCharacteristics.HasType(card, CardType.Artifact)
                && !source.IsEffectivelyCreature() && !CurrentCharacteristics.HasType(card, CardType.Land)
                && frame.Costs is [CostDef.Mana, CostDef.SacrificeSelf]
                && !source.Abilities.Any(other => other is IActivatedAbility activation && activation != ability
                    || other is IStaticAbility))
                return weights.HandSize;
            return weights.HandSize + CostDelta(ability, self, weights);
        }

        if (ExiledCastActivationPolicy.Worth(ability, ctx) is { } freeCast)
            return freeCast ? weights.HandSize + weights.Tempo : 0;

        // A card-selection mana sink spends mana the bot's spells and held-up
        // answers would use. It is taken only at the opponent's end step
        // (CR 513), when that mana untaps next. A sacrifice about to leave anyway makes the draw timely,
        // as does otherwise spare mana for the graveyard draw.
        if (!AtOpponentsEndStep(ctx, self) && !GraveyardDrawActivation.Judges(ability)
            && IsCardSelectionManaSink(ability, self)
            && !((CreatureSacrificeActivationPolicy.Fodder(ability, self) ?? SacrificedSource(ability)) is { } leaving
                && SacrificeSituation.IsDoomed(leaving)))
            return 0;

        // A creature token for a spare graveyard card is worth a card, as in every joined instruction (SequenceWorth). So is the
        // counter another ability makes one from.
        if (GraveyardHateActivationPolicy.ExileIsThePrice(ability, self, ctx))
            return weights.HandSize + CostDelta(ability, self, weights);

        if (LinkedGraveyardExilePolicy.Worth(ability, ctx) is { } linkedExile)
            return linkedExile ? weights.Tempo : 0;

        if (TreasureExileActivationPolicy.Worth(ability, ctx) is { } exile)
            return exile ? weights.Tempo : 0;

        // CR 701.21a — a cost that sacrifices permanents the bot chooses is
        // weighed by what it gives up against what it buys
        // (CreatureSacrificeActivationPolicy, shared with the engine's bot).
        // A card's worth in points is a card in hand in the eval.
        if (CreatureSacrificeActivationPolicy.Worth(ability, self, ctx.AllPlayers) is { } worth)
        {
            return worth > 0
                ? weights.HandSize * worth / CreatureSacrificeActivationPolicy.PointsPerCard
                : -(weights.ManaSources + weights.KeyCardInPlay);
        }

        // The shared policy has weighed the source against what the damage takes; a player is its aim only for the last of
        // their life (CR 704.5a) or when the source is leaving anyway.
        if (SacrificedSource(ability) is not null && TargetedDamageActivationPolicy.Judges(ability))
            return TargetedDamageActivationPolicy.AimOf(new PriorityAction.ActivateAbility(ability, []), ctx) switch
            {
                Player => weights.BoardPower * 10,
                null => 0,
                _ => weights.HandSize + weights.Tempo,
            };

        if (DelayedCombatActivation.HostAttackGain(ctx, ability) is { } hostAttack)
            return weights.HandSize * hostAttack / CreatureSacrificeActivationPolicy.PointsPerCard;

        if (InstructionWorth.ActivationGain(ability, ctx) is { } instruction)
            return weights.HandSize * instruction / CreatureSacrificeActivationPolicy.PointsPerCard;

        if (RevealDamageActivationPolicy.Worth(ability, ctx) is { } reveal)
            return reveal ? weights.Tempo : 0;

        if (GraveyardReturnPolicy.Gain(ability, ctx) is { } gain)
            return weights.HandSize * gain / CreatureSacrificeActivationPolicy.PointsPerCard;

        var costDelta = CostDelta(ability, self, weights);
        var effectDelta = EffectDelta(ability, ctx, self, weights);
        return costDelta + effectDelta;
    }

    private static Permanent? SacrificedSource(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: Permanent source }
            && frame.Costs.Any(static cost => cost is CostDef.SacrificeSelf) ? source : null;

    /// <summary>
    /// CR 702.49 — what ninjutsu changes on the board: the card comes in
    /// tapped and attacking, unblocked, and the attacker it replaces goes back
    /// to the hand (the one the cost offers first, which is the one the bot
    /// returns: a card before a token, then the least power). Worth it when
    /// the card hits harder than what it replaces, or has an ability that its
    /// combat damage or presence pays off; a returned card costs the tempo of
    /// casting it again, and a returned token is gone (CR 111.7).
    /// </summary>
    private static double NinjutsuDelta(IActivatedAbility ability, Player self, ArchetypeWeights weights)
    {
        var returned = ability.Costs.OfType<IChooseCardsCost>()
            .SelectMany(c => c.EligibleCards(self)).OfType<Permanent>().FirstOrDefault();
        if (returned is null || ability.Source is not Permanent card) return -weights.Tempo;

        var (inPower, inToughness) = card is Creature c ? (Math.Max(0, c.Power), Math.Max(0, c.Toughness)) : (0, 0);
        var (outPower, outToughness) = returned is Creature r ? (Math.Max(0, r.Power), Math.Max(0, r.Toughness)) : (0, 0);
        var delta = weights.BoardPower * (inPower - outPower) + weights.BoardToughness * (inToughness - outToughness);
        // The hand keeps its size when a card comes back; a token does not.
        if (returned.IsToken) delta -= weights.HandSize;
        else delta -= weights.Tempo * 0.5;
        // A triggered ability (most print "deals combat damage to a player")
        // or a planeswalker is what the swap is for.
        if (card.Abilities.OfType<ITriggeredAbility>().Any()) delta += weights.HandSize * 0.5;
        if (card is Planeswalker) delta += weights.KeyCardInPlay;
        return delta;
    }

    /// <summary>
    /// A mana sink that only finds cards: an instant-speed activation with a
    /// mana cost and no target whose printed effect is card selection in
    /// every instruction (Monumental Henge's "look at the top five … put it
    /// into your hand … put the rest on the bottom"), read by
    /// <see cref="PrintedAbilityEffects"/> from the card's Oracle text. An
    /// ability with any other instruction acts on the game (Relic of
    /// Progenitus's "Exile all graveyards. Draw a card.") and is scored on
    /// its effect, so it can answer something on the stack. The mana cost is
    /// not in the projection (<see cref="CostDelta"/>), and spending it in the
    /// bot's own turn tapped Azorius Control out of Counterspell, so a sink
    /// waits for the opponent's end step.
    /// </summary>
    public static bool IsCardSelectionManaSink(IActivatedAbility ability) =>
        IsCardSelectionManaSink(ability, activator: null);

    private static bool IsCardSelectionManaSink(IActivatedAbility ability, Player? activator)
    {
        if (ability is not ActivatedAbility concrete || concrete.IsSorcerySpeed) return false;
        if (concrete.TargetRequests.Count > 0 || !ability.Costs.Any(static cost => cost is ManaCostCost)) return false;
        var kinds = PrintedAbilityEffects.Of(ability);
        return kinds is { Count: > 0 } && kinds.All(k => k == PrintedAbilityEffects.EffectKind.CardSelection)
            && ActivationLegality.PreviewManaCost(ability, activator ?? (ability.Source as ICard)?.Controller ?? ability.Controller)
                .CheapestTotal > 0;
    }

    /// <summary>The end step of a turn that is not the bot's (CR 513).</summary>
    public static bool AtOpponentsEndStep(GameContext ctx, Player self) =>
        ctx.CurrentPhase == StepStateType.End && !ReferenceEquals(ctx.ActivePlayer, self);

    // ----- Land-fetch shape (fetchlands / Evolving Wilds / Prismatic Vista) -----

    private static readonly (string Token, CardSubtype Subtype)[] BasicLandTypes =
        BasicLandManaColors.Map.Keys.Select(type => (type.ToString(), type)).ToArray();

    /// <summary>Rules 602.2 and 701.23. Read a land's tap, life and sacrifice search from its definition.
    /// Other lands keep the existing evaluation of their cost and effect description.</summary>
    private static (IReadOnlyList<CardSubtype> Types, int Life)? FetchLandCostAndTypes(IActivatedAbility ability)
    {
        if (ability.Source is not Land || ability is not ActivatedAbility concrete) return null;
        if (concrete.Definition is ActivatedAbilityDef
            {
                Costs: [CostDef.TapSelf, CostDef.Life life, CostDef.SacrificeSelf],
                Effect: EffectDef.SearchForLands
                {
                    Zones: Majik.Core.Zones.SearchZones.Library,
                    To: FoundLandsGo.OntoTheBattlefield,
                } search,
            } && LandQuality.NamedTypes(search.Finds) is { } types)
            return (types, life.Amount);

        if (!ability.Costs.OfType<AdditionalCost>().Any(c => c.CostType == AdditionalCostType.Sacrifice)) return null;
        var text = string.Join(" | ", concrete.Effects.Select(e => (e.Description ?? string.Empty).ToLowerInvariant()));
        if (!Mentions(text, "search") || !Mentions(text, "librar") || !Mentions(text, "battlefield")) return null;
        var wantedTypes = BasicLandTypes.Where(type => text.Contains(type.Token, StringComparison.OrdinalIgnoreCase))
            .Select(type => type.Subtype).ToList();
        var lifeCost = ability.Costs.OfType<AdditionalCost>()
            .Where(c => c.CostType == AdditionalCostType.PayLife)
            .Sum(c => ExtractInt(c.Description, fallback: 1));
        return (wantedTypes, lifeCost);
    }

    /// <summary>
    /// Score a land-fetch activation. Cracking is almost always correct —
    /// mana-neutral (fetched land replaces the sacrificed source), thins the
    /// deck, and fixes colours — so it gets a modest strictly-positive delta
    /// whenever our library may hold a fetchable land. Two hold-backs:
    /// certainly no target left (pure loss: life + a land for nothing) and
    /// critically low life when the cost includes a life payment.
    /// </summary>
    private static double LandFetchDelta(
        Player self, IReadOnlyList<CardSubtype> wantedTypes, int lifeCost, ArchetypeWeights weights)
    {
        // CR 401.2 — nobody looks at a library: worked out from the bot's own
        // deck less what it can see (SeatLibrary).
        var hasTarget = SeatLibrary.MayHoldLand(self, wantedTypes);

        if (!hasTarget)
        {
            // Cracking with no target = pay the costs for nothing. Strongly
            // negative so Pass always wins.
            return -(weights.ManaSources + weights.LifeDelta);
        }

        // Pay-life caution: hold the fetch when the life payment would eat
        // into the last couple of points (e.g. at 2 life vs a pay-1 fetch).
        if (lifeCost > 0 && self.LifeTotal <= lifeCost + 2)
        {
            return -weights.LifeDelta * lifeCost;
        }

        // Mana-neutral free value: thinning + fixing. Modest positive —
        // reliably beats Pass without outbidding real spells (a fresh land
        // drop still scores higher at ManaSources * 1).
        return weights.ManaSources * 0.5 + weights.Tempo * 0.25;
    }

    /// <summary>
    /// CR 606 — projected BoardEval delta for activating a planeswalker
    /// loyalty ability. Loyalty abilities are their own shape
    /// (<see cref="LoyaltyAbility"/>), pre-pay their cost as loyalty change,
    /// and resolve their effects off the stack. The heuristic: a loyalty
    /// ability is broadly favourable (it protects the walker by adding
    /// loyalty, or spends loyalty for an effect), so we give a baseline
    /// keep-the-walker-active bump plus the same effect-intent sniff used for
    /// activated abilities. Plus / ultimate abilities additionally credit the
    /// loyalty they bank (a more loaded walker is worth more); minus abilities
    /// that remove a threat lean on the effect sniff (destroy / damage), and
    /// the loyalty spent is a mild cost. Always at least slightly positive so
    /// the bot uses its planeswalkers rather than letting them idle.
    /// </summary>
    public static double ProjectLoyaltyDelta(
        LoyaltyAbility ability,
        GameContext ctx,
        Player self,
        ArchetypeWeights weights)
    {
        // Effect-intent sniff over the loyalty ability's own effect
        // descriptions + the source name (same vocabulary as EffectDelta).
        var description = string.Join(" | ",
            ability.Effects.Select(e => (e.Description ?? string.Empty).ToLowerInvariant()));
        var sourceName = (ability.Source.Name ?? string.Empty).ToLowerInvariant();
        var combined = description + " | " + sourceName;

        var oppHasBigThreat = OpponentThreat.Others(ctx, self)
            .Any(o => o.Zones.Battlefield.GetCards().OfType<Creature>().Any(c => c.CombatDamagePower() >= 3));

        double delta;

        if (ability.LoyaltyChange >= 0)
        {
            // Plus / zero ability: banks loyalty (protects the walker) and
            // generally develops our board. Credit the loyalty gained as a
            // small key-card-stability bump, plus any effect payoff.
            delta = weights.KeyCardInPlay * 0.25 * Math.Max(1, ability.LoyaltyChange + 1);
        }
        else
        {
            // Minus ability: spends loyalty for a (usually stronger) effect.
            // Mild cost for the loyalty burned; the effect sniff supplies the
            // upside (removal against a threat scores high).
            delta = -weights.KeyCardInPlay * 0.1 * -ability.LoyaltyChange;
        }

        // Effect payoff — removal is the high-value case the spec calls out.
        if (Mentions(combined, "destroy", "exile target", "return target", "sacrifice"))
        {
            // Removal with nothing of the opponent's to remove (or, for "you
            // may sacrifice a creature. When you do, ...", nothing of ours to
            // sacrifice) is worth nothing: only the loyalty spent counts.
            if (!RemovalHasWork(combined, OpponentThreat.Others(ctx, self), self)) return delta;
            delta += oppHasBigThreat
                ? weights.OpponentThreats * -2 + weights.Tempo
                : weights.OpponentThreats * -1 + weights.Tempo * 0.5;
        }
        else if (Mentions(combined, "deals", "damage", "loses") && Mentions(combined, "life"))
        {
            delta += weights.LifeDelta * 1.0 + weights.Tempo * 0.25;
        }
        else if (Mentions(combined, "draw"))
        {
            delta += weights.HandSize * ExtractInt(combined, fallback: 1);
        }
        else if (Mentions(combined, "create", "token"))
        {
            delta += weights.BoardPower + weights.BoardToughness;
        }
        else
        {
            delta += weights.Tempo * 0.3;
        }

        return delta;
    }

    /// <summary>Whether a removal-shaped loyalty ability has something to do:
    /// an opponent controls a creature or planeswalker (any nonland
    /// permanent when the text names neither), and, when its removal is
    /// bought by sacrificing a creature of ours, we control one.</summary>
    private static bool RemovalHasWork(string text, IEnumerable<Player> opponents, Player self)
    {
        var namesCreatureOrWalker = Mentions(text, "creature", "planeswalker");
        var oppHasTarget = opponents.SelectMany(o => o.Zones.Battlefield.GetCards()).Any(c => namesCreatureOrWalker
            ? c.HasType(Majik.Core.Cards.Types.CardType.Creature) || c.HasType(Majik.Core.Cards.Types.CardType.Planeswalker)
            : !c.HasType(Majik.Core.Cards.Types.CardType.Land));
        if (!oppHasTarget) return false;
        if (Mentions(text, "you may sacrifice a creature")
            && !self.Zones.Battlefield.GetCards().Any(c => c.HasType(Majik.Core.Cards.Types.CardType.Creature)))
            return false;
        return true;
    }

    // ----- Cost side -----

    /// <summary>Negative delta from paying the activation's costs.
    /// Mana costs are excluded — the BoardEval ManaSources term counts
    /// lands-in-play (not untapped mana), so spending mana for an activation
    /// in our own main doesn't shrink the eval. Tap / sacrifice / pay-life
    /// DO shrink eval because they move state outside that window.</summary>
    private static double CostDelta(IActivatedAbility ability, Player self, ArchetypeWeights weights)
    {
        double delta = 0;
        foreach (var cost in ability.Costs)
        {
            switch (cost)
            {
                case AdditionalCost ac:
                    switch (ac.CostType)
                    {
                        case AdditionalCostType.PayLife:
                            // PayLife N: -LifeDelta * N. Description carries
                            // the number; cheapest parse is regex-free string
                            // scan since cost text is "Pay N life".
                            delta -= weights.LifeDelta * ExtractInt(ac.Description, fallback: 1);
                            break;
                        case AdditionalCostType.Sacrifice:
                            // Sacrificing a creature loses BoardPower + Toughness
                            // (best-case proxy: average vanilla 2/2). Sacrificing
                            // self when source is a creature loses its actual
                            // stats. Non-creature sacrifices lose a ManaSources
                            // unit (close enough for v1 — a sac'd Treasure /
                            // Clue is a one-shot tempo loss).
                            if (SacrificedSource(ability) is { } leaving && SacrificeSituation.IsDoomed(leaving)) break;
                            if (ability.Source is Creature selfCrt)
                            {
                                delta -= weights.BoardPower * Math.Max(0, selfCrt.Power);
                                delta -= weights.BoardToughness * Math.Max(0, selfCrt.Toughness);
                            }
                            else if (ability.Source is Land)
                            {
                                delta -= weights.ManaSources;
                            }
                            else
                            {
                                delta -= weights.KeyCardInPlay * 0.5;
                            }
                            break;
                        case AdditionalCostType.Tap:
                            // Tapping a creature source = lose ability to attack /
                            // block this turn (Tempo). Tapping a non-creature
                            // (land, artifact) is essentially free — the source
                            // is built to tap. Don't double-count it.
                            if (ability.Source is Creature)
                            {
                                delta -= weights.Tempo * 0.5;
                            }
                            break;
                    }
                    break;

                case DiscardSelfCost when ability is ActivatedAbility
                    { Definition: ActivatedAbilityDef { Costs: [CostDef.Mana, CostDef.DiscardSelf] }, Source: ICard spell }:
                    delta -= weights.HandSize * (TopSelection.IsFarFromCast(spell, self) ? 0.5 : 1);
                    break;

                case ManaCostCost _:
                    // Mana cost — see <see cref="CostDelta"/> doc: not deducted.
                    break;

                default:
                    // RemoveCounter / SacrificeAnother / DiscardSelf — small
                    // generic penalty. Refinable per-cost in future.
                    delta -= weights.HandSize * 0.25;
                    break;
            }
        }
        return delta;
    }

    // ----- Effect side -----

    /// <summary>Positive delta from the ability's effect. Sniffs the
    /// effect description strings for intent verbs. Falls back to a tiny
    /// Tempo bump when nothing matches, so abilities still beat Pass when
    /// nothing else is competing.</summary>
    private static double EffectDelta(IActivatedAbility ability, GameContext ctx, Player self, ArchetypeWeights weights)
    {
        // ActivatedAbility is the only IActivatedAbility impl today; cast
        // lets us read effect descriptions for intent sniffing. If a future
        // impl shows up without Effects, we fall back to default Tempo.
        if (ability is not ActivatedAbility concrete)
        {
            return weights.Tempo * 0.5;
        }

        if (concrete.Definition is ActivatedAbilityDef
            {
                Costs: [CostDef.Mana, CostDef.DiscardSelf],
                Effect: EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed { Value: 1 } } tokens,
            } && tokens.Token == Majik.Core.Tokens.PredefinedToken.Treasure)
        {
            // A one-shot mana source matters most while mana is scarce.
            return weights.ManaSources * (concrete.Source is ICard spell && TopSelection.IsFarFromCast(spell, self) ? 1 : 0.25);
        }

        var description = string.Join(" | ",
            concrete.Effects.Select(e => (e.Description ?? string.Empty).ToLowerInvariant()));
        var sourceName = SourceName(ability).ToLowerInvariant();
        var combined = description + " | " + sourceName;

        // Removal reaches any opponent, so any opponent's board makes it worth using.
        var opposingCreatures = OpponentThreat.Others(ctx, self)
            .SelectMany(o => o.Zones.Battlefield.GetCards().OfType<Creature>())
            .ToList();
        var oppHasCreature = opposingCreatures.Count > 0;
        var oppHasBigThreat = opposingCreatures.Any(c => c.CombatDamagePower() >= 3);
        // CR 502.3: a tapped opposing permanent kept tapped for a turn. RequiredTargetsPolicy says there is one.
        if (concrete.Definition is ActivatedAbilityDef { Effect: EffectDef.DoesNotUntapNextStep { Who: Affected.Target } })
            return weights.OpponentThreats * -1;

        var ourCreatures = self.Zones.Battlefield.GetCards().OfType<Creature>().ToList();
        var ourCreatureCount = ourCreatures.Count;
        var ourLifeLow = self.LifeTotal <= 8;
        var combatRelevant = CombatRelevant(ctx, self);

        // Removal / burn / wipe — most valuable when opp has board.
        // "destroy target" / "exile target" / "deals N damage" / "return target to hand".
        if (Mentions(combined, "destroy", "exile target", "return target"))
        {
            return oppHasBigThreat
                ? weights.OpponentThreats * -3 + weights.Tempo * 2
                : oppHasCreature
                    ? weights.OpponentThreats * -2 + weights.Tempo
                    : weights.Tempo * 0.25;
        }

        if (Mentions(combined, "deals", "damage"))
        {
            // Burn: damage-to-player / damage-to-creature. Without a parsed
            // amount, assume 1-2 damage (typical pinger). Burn archetype
            // values LifeDelta heavily — Burn weight floats this above the
            // pump alternatives even on low-board states.
            var amount = ExtractInt(combined, fallback: 2);
            if (oppHasBigThreat) return weights.OpponentThreats * -1 + weights.LifeDelta * amount * 0.5;
            return weights.LifeDelta * amount * 0.5 + weights.Tempo * 0.25;
        }

        // #4299 / CR 701.5b: nothing to counter when every opposing spell can't be countered.
        if (Mentions(combined, "counter target") && !ctx.Stack.IsEmpty
            && ctx.Stack.GetAll().Any(o => !ReferenceEquals(o.Controller, ctx.Self)
                && Majik.Core.Players.Agents.TargetPoolDefaults.IsCounterable(o)))
        {
            return weights.Tempo * 3 + weights.OpponentThreats * -1;
        }

        if (Mentions(combined, "draw"))
        {
            return weights.HandSize * CardsDrawn(combined);
        }

        if (Mentions(combined, "gain") && Mentions(combined, "life"))
        {
            var amount = ExtractInt(combined, fallback: 2);
            return ourLifeLow ? weights.LifeDelta * amount : weights.LifeDelta * amount * 0.4;
        }

        if (Mentions(combined, "+1/+1 counter", "puts a +1/+1", "put a +1/+1"))
        {
            // Pump-style — only valuable when combat is upcoming and we have
            // a creature to put it on. Outside combat phases, no immediate
            // payoff: return 0 so PriorityAction.Pass (which ties at the
            // current eval) wins the strict-greater argmax.
            if (ourCreatureCount == 0) return 0;
            if (!combatRelevant) return 0;
            return weights.BoardPower * 1 + weights.BoardToughness * 1;
        }

        if (Mentions(combined, "gets +", "+x/+x", "gains flying", "gains trample",
                     "gains first strike", "gains lifelink", "gains haste"))
        {
            // Pump / keyword grant — combat-dependent. See "+1/+1 counter"
            // branch above for the zero-return rationale.
            if (ourCreatureCount == 0) return 0;
            if (!combatRelevant) return 0;
            return weights.BoardPower * 1.5;
        }

        if (Mentions(combined, "create", "token"))
        {
            // Token: assume 1/1 vanilla unless number hints at bigger.
            var amount = ExtractInt(combined, fallback: 1);
            return weights.BoardPower * amount + weights.BoardToughness * amount;
        }

        // Both wordings: oracle text says "search your library"; the engine's
        // generated effect descriptions say "search library for …".
        if (Mentions(combined, "search your library", "search library"))
        {
            return weights.ManaSources * 0.5 + weights.HandSize * 0.5;
        }

        // Default — tiny tempo bump. Lets a free / mana-only activation
        // beat Pass when nothing else is in the running, but doesn't
        // outscore a real spell.
        return weights.Tempo * 0.3;
    }

    // ----- helpers -----

    /// <summary>True iff combat damage is still ahead in this turn — i.e.
    /// we're at end of opp's combat or earlier on our turn (pre-combat / combat
    /// steps). Pump activations during post-combat / end-step are dead weight.</summary>
    private static bool CombatRelevant(GameContext ctx, Player self)
    {
        var phase = ctx.CurrentPhase;
        // Mid-combat: pump always relevant.
        if (phase == StepStateType.DeclareAttackers
            || phase == StepStateType.DeclareBlockers
            || phase == StepStateType.CombatDamage
            || phase == StepStateType.BeginningOfCombat)
        {
            return true;
        }
        // Pre-combat / our main with attackers planned: combat is still
        // ahead this turn. We don't have a "combat plan" oracle here, so
        // approximate as "our turn AND we have untapped creatures AND
        // current phase precedes combat".
        if (ReferenceEquals(ctx.ActivePlayer, self)
            && phase is { } mainPhase && mainPhase.IsMain())
        {
            // Either main phase gates pump here. Pre-combat is the more
            // useful pump window (combat is still ahead); over-grants pumping
            // in post-combat main, but
            // that's the same eager behaviour as today, just bounded by
            // the rest of the cost gate.
            var untappedCreatures = self.Zones.Battlefield.GetCards()
                .OfType<Creature>().Any(c => !c.IsTapped && !c.HasSummoningSickness);
            return untappedCreatures;
        }
        return false;
    }

    private static bool Mentions(string text, params string[] needles)
    {
        foreach (var n in needles)
        {
            if (text.Contains(n, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static readonly Regex DrawnCards = new(
        @"\bdraws? (?<n>an?|one|two|three|four|five|six|seven|\d+)\b(?= (?:\w+ )?card)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>How many cards the text draws. A description can be the printed line, whose first number is in
    /// its cost ("{2}{U}, {T}: Draw a card, then discard a card.", CR 602.1a), so the number is read where the
    /// draw is. A draw of no stated number is read as before: the first number, else one.</summary>
    private static int CardsDrawn(string text) => DrawnCards.Match(text) is { Success: true } draw
        ? draw.Groups["n"].Value.ToLowerInvariant() switch
        {
            "a" or "an" or "one" => 1,
            "two" => 2,
            "three" => 3,
            "four" => 4,
            "five" => 5,
            "six" => 6,
            "seven" => 7,
            var digits => int.TryParse(digits, out var n) ? n : 1,
        }
        : ExtractInt(text, fallback: 1);

    /// <summary>Pull the first integer out of a description like
    /// "Pay 3 life" or "deals 2 damage". Returns <paramref name="fallback"/>
    /// when none found.</summary>
    private static int ExtractInt(string text, int fallback)
    {
        var i = 0;
        while (i < text.Length)
        {
            if (char.IsDigit(text[i]))
            {
                var j = i;
                while (j < text.Length && char.IsDigit(text[j])) j++;
                if (int.TryParse(text.AsSpan(i, j - i), out var v)) return v;
                i = j;
            }
            else i++;
        }
        return fallback;
    }

    private static string SourceName(IActivatedAbility ability)
        => ability.Source is ICard c ? (c.Name ?? string.Empty) : string.Empty;
}
