using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' one rule for a cost that sacrifices permanents the player chooses (CR 701.21a): an activated
/// ability's ("Sacrifice an artifact: ..."), a spell's additional cost (Village Rites), its alternative cost
/// (Fireblast) or a part of its flashback cost (Dread Return). Whatever the kinds it takes, it weighs, in <see cref="SacrificeTradePolicy.Value"/> points:
/// <list type="bullet">
///   <item>what is given up: the permanents the bot's sacrifice choice puts first
///   (<see cref="SacrificeTradePolicy.LeastValuableFirst{T}"/>), at
///   <see cref="SacrificeTradePolicy.CostOfGivingUp"/>;</item>
///   <item>the life paid (1 point a life), never paid below <see cref="LifeFloor"/>;</item>
///   <item>what it buys (<see cref="SacrificeGain"/>), <see cref="SacrificeGain.Win"/> when it wins.</item>
/// </list>
/// Nothing but a win is bought with the blocker that keeps the bot alive
/// (<see cref="SacrificeSituation.OpensALethalAttack"/>).
/// An effect that cannot be read is worth <see cref="UnreadGain"/>, so only what is nearly free pays for it.
/// </summary>
public static class CreatureSacrificeActivationPolicy
{
    /// <summary>What a card drawn is worth: about an average two-mana card.</summary>
    public const int PointsPerCard = 4;

    /// <summary>The bot pays no life that would take it below this.</summary>
    public const int LifeFloor = 5;

    /// <summary>What an effect the bot cannot read is taken to be worth: no more than a plain token.</summary>
    public const int UnreadGain = 2;

    /// <summary>What a counter adds: one power and one toughness.</summary>
    internal const int CounterBonus = 2;

    /// <summary>The cost of <paramref name="ability"/> that sacrifices permanents <paramref name="self"/>
    /// chooses, or null. (The name is from when only creatures were judged.)</summary>
    public static ISacrificeChoiceCost? CreatureCost(IActivatedAbility ability, Player self)
    {
        // A loop, not a query: every activation a bot is offered comes through here.
        foreach (var cost in ability.Costs)
        {
            // With fewer than the cost asks for, nothing can be given up.
            if (cost is ISacrificeChoiceCost sacrifice
                && sacrifice.EligiblePermanents(self) is { Count: > 0 } eligible
                && eligible.Count >= sacrifice.SacrificeCount)
                return sacrifice;
        }
        return null;
    }

    /// <summary>The permanent the bot would sacrifice first: the one its sacrifice choice puts first.</summary>
    public static Permanent? Fodder(IActivatedAbility ability, Player self) =>
        CreatureCost(ability, self) is { } cost
            ? InPaymentOrder(cost, ability, self).FirstOrDefault()
            : null;

    /// <summary>Every permanent the bot would sacrifice for that cost, in the same order; none without such a cost.</summary>
    internal static IReadOnlyList<Permanent> Fodders(IActivatedAbility ability, Player self) =>
        CreatureCost(ability, self) is { } cost
            ? [.. InPaymentOrder(cost, ability, self).Take(cost.SacrificeCount)]
            : [];

    /// <summary>A creature that returns to the battlefield when it dies:
    /// undying without a +1/+1 counter, persist without a -1/-1 counter.</summary>
    public static bool ReturnsWhenItDies(Permanent p) =>
        // CR 111.8 — a token that has left the battlefield cannot come back.
        !p.IsToken
        && ((CombatAbilities.HasKeyword(p, "Undying") && p.Counters.Count(CounterType.PlusOnePlusOne) == 0)
        || (CombatAbilities.HasKeyword(p, "Persist") && p.Counters.Count(CounterType.MinusOneMinusOne) == 0));

    /// <summary>
    /// Whether <paramref name="self"/> should activate <paramref name="ability"/> for what its costs make it
    /// sacrifice. Null when no cost sacrifices a chosen permanent: the bot's own scoring decides.
    /// </summary>
    public static bool? WorthActivating(IActivatedAbility ability, Player self, IReadOnlyList<Player> players) =>
        Worth(ability, self, players) is { } worth ? worth > 0 : null;

    /// <summary>The trade's net worth, an effect that cannot be read counting <see cref="UnreadGain"/>; null
    /// when no cost sacrifices a chosen permanent.</summary>
    public static int? Worth(IActivatedAbility ability, Player self, IReadOnlyList<Player> players) =>
        Trade(ability, self, players) is var (read, net) ? net ?? read : null;

    /// <summary>The trade's net worth in <see cref="SacrificeTradePolicy.Value"/> points (see the class
    /// summary), or null when the effect cannot be read or nothing is chosen. A payment below the life floor or a
    /// draw beyond the library is valued at <see cref="int.MinValue"/>.</summary>
    public static int? Net(IActivatedAbility ability, Player self, IReadOnlyList<Player> players) =>
        Trade(ability, self, players) is var (_, net) ? net : null;

    /// <summary>Whether activating <paramref name="ability"/>, again and again if need be, wins: the one case a
    /// bot repeats a sacrifice in the same turn.</summary>
    public static bool Wins(IActivatedAbility ability, Player self, IReadOnlyList<Player> players) =>
        Net(ability, self, players) is { } net && net >= SacrificeGain.Win / 2;

    /// <summary>
    /// Whether a bot leaves <paramref name="action"/> alone: an activation or a cast that sacrifices permanents
    /// it chooses, for less than they are worth to it. Both bot agents ask this.
    /// </summary>
    public static bool Refuses(PriorityAction action, GameContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return action switch
        {
            PriorityAction.ActivateAbility a => WorthActivating(a.Ability, ctx.Self, ctx.AllPlayers) == false,
            PriorityAction.CastSpell c => NetCast(c.Card, c.AlternativeCost, c.AdditionalCosts, ctx, c.ZonePermissionId) <= 0,
            _ => false,
        };
    }

    /// <summary>What the bot must target for <paramref name="action"/> to buy what it was judged by (the creature it
    /// kills or pumps, the opponent it finishes); null when nothing is sacrificed for it or the target does not matter.
    /// </summary>
    public static object? AimOf(PriorityAction? action, GameContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        object? aim = null;
        if (action is PriorityAction.ActivateAbility a) Trade(a.Ability, ctx.Self, ctx.AllPlayers, out aim);
        if (action is PriorityAction.CastSpell c) NetCast(c.Card, c.AlternativeCost, c.AdditionalCosts, ctx, out aim, c.ZonePermissionId);
        return aim;
    }

    /// <summary>The opponents' permanents that are leaving already, when <paramref name="ability"/> sacrifices a
    /// chosen permanent: no target for it, when there is another or none is needed.</summary>
    public static IEnumerable<Permanent> NoTargetFor(IActivatedAbility ability, GameContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(ctx);
        return ability.Costs.OfType<ISacrificeChoiceCost>().Any()
            ? ctx.AllPlayers.Where(p => !ReferenceEquals(p, ctx.Self))
                .SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>().Where(SacrificeSituation.IsDoomed)
            : [];
    }

    /// <summary>Takes <paramref name="aim"/> for <paramref name="request"/> when it asks for one target and
    /// <paramref name="aim"/> is a legal one (or holds one, when several are equally right).</summary>
    public static bool TryAim(TargetRequest request, object? aim, out IReadOnlyList<object> targets)
    {
        ArgumentNullException.ThrowIfNull(request);
        targets = [];
        if (aim is null || request.MinTargets > 1 || request.MaxTargets < 1) return false;
        targets = (aim as IEnumerable<object> ?? [aim]).Where(request.LegalCandidates.Contains).Take(1).ToList();
        return targets.Count == 1;
    }

    /// <summary>The net worth of casting <paramref name="card"/> for a cost that sacrifices chosen permanents,
    /// or null when the bot would not sacrifice a permanent for it.</summary>
    public static int? NetCast(ICard card, IAlternativeCost? alternative, IReadOnlyList<IAdditionalCost>? offered,
        GameContext ctx, string? permissionId = null) => NetCast(card, alternative, offered, ctx, out _, permissionId);

    private static int? NetCast(ICard card, IAlternativeCost? alternative, IReadOnlyList<IAdditionalCost>? offered,
        GameContext ctx, out object? aim, string? permissionId)
    {
        aim = null;
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(ctx);
        var self = ctx.Self;
        // Every cast a bot is offered comes through here: a card that prints no sacrifice is left before its
        // definition is looked up.
        var graveyard = Definitions.CastWayDef.SelectedGraveyardWay(card, alternative, permissionId);
        if (graveyard is null && alternative is not ISacrificeChoiceCost && offered is not { Count: > 0 }
            && PrintedOracle(card)?.Contains("acrifice", StringComparison.Ordinal) != true)
            return null;
        List<Permanent>? given = null;
        var cost = 0;
        void Give(IEnumerable<Permanent> eligible, int count)
        {
            given ??= new List<Permanent>();
            foreach (var p in SacrificeTradePolicy.LeastValuableFirst(eligible.Where(e => !given.Contains(e)))
                         .Take(count))
            {
                given.Add(p);
                cost += SacrificeTradePolicy.CostOfGivingUp(p);
            }
        }

        var definition = ctx.SpellDefinitions?.Invoke(card, self);
        foreach (var additional in (definition?.AdditionalCostsOrEmpty ?? Array.Empty<IAdditionalCost>())
                     .Concat(offered ?? Array.Empty<IAdditionalCost>())
                     .Concat(Game.Casting.CastCosts.FlashbackParts(alternative, card))
                     .Concat(graveyard?.Additions().Select(part => part.AsAdditionalCost()) ?? []))
            if (BotPolicies.PriceBranchValue.Payment(ctx, card, alternative, additional) is ISacrificeChoiceCost sacrifice)
                Give(sacrifice.EligiblePermanents(self), sacrifice.SacrificeCount);

        if (alternative is ISacrificeChoiceCost instead)
            Give(instead.EligiblePermanents(self), instead.SacrificeCount);
        if (alternative is PrintedAlternativeCost printed)
            for (var i = 0; i < printed.Spec.Parts.Count; i++)
                if (printed.Spec.Parts[i].Action == AlternativeCostAction.Sacrifice)
                    Give(printed.Eligible(i, card, self).OfType<Permanent>(), printed.Spec.Parts[i].Count);

        if (given is not { Count: > 0 }) return null;
        // CR 508.1, 704.5a. Keep an attacker that can already finish the game this turn.
        if (definition?.Effect is EffectDef.SearchForLands { To: FoundLandsGo.IntoYourHand } search
            && SearchWorth.JudgesDestination(search)
            && ReferenceEquals(ctx.ActivePlayer, self) && ctx.CurrentPhase == StateMachine.StepStateType.PreCombatMain)
        {
            foreach (var permanent in given)
                if (permanent.IsEffectivelyCreature() && SacrificeGain.OpenAttack(permanent, ctx) >= SacrificeGain.Win)
                    return int.MinValue;
        }
        if (self.Game?.Services.Triggers.HasWatchedDepartures == true
            && DepartureWatchValue.SacrificeLoses(self, given,
                BotLifePolicy.LifePaidBy(new PriorityAction.CastSpell(card, [], AlternativeCost: alternative, AdditionalCosts: offered))))
            return int.MinValue;
        var gain = SacrificeGain.OfSpell(card, self, ctx.AllPlayers, given[0], out aim) ?? UnreadGain;
        return gain == int.MinValue
            || gain < SacrificeGain.Win && SacrificeSituation.OpensALethalAttack(self, ctx.AllPlayers, given)
            ? int.MinValue
            : gain - cost;
    }

    private static string? PrintedOracle(ICard card) => string.IsNullOrEmpty(card.Name)
        ? null
        : CardData.EmbeddedCardRepository.Shared.GetByName(card.Name)?.OracleText;

    // (the gain of the sacrifice when the effect cannot be read, the net when it can)
    private static (int Unread, int? Net)? Trade(IActivatedAbility ability, Player self, IReadOnlyList<Player> players) =>
        Trade(ability, self, players, out _);

    private static (int Unread, int? Net)? Trade(IActivatedAbility ability, Player self, IReadOnlyList<Player> players,
        out object? aim)
    {
        aim = null;
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(players);
        // A same-turn play trades against the mana and the land play still available.
        if (TreasureExileActivationPolicy.Judges(ability) || CreatureCost(ability, self) is not { } cost) return null;
        var eligible = InPaymentOrder(cost, ability, self);
        // Every cost of the kind is paid ("Sacrifice three Foods" is three of them), each with something else.
        var gives = eligible.Take(cost.SacrificeCount).ToList();
        foreach (var other in ability.Costs.OfType<ISacrificeChoiceCost>().Where(c => !ReferenceEquals(c, cost)))
            gives.AddRange(SacrificeTradePolicy.LeastValuableFirst(other.EligiblePermanents(self).Except(gives), ability.Source)
                .Take(other.SacrificeCount));
        var given = gives.Sum(SacrificeTradePolicy.CostOfGivingUp);
        var life = BotLifePolicy.ActivationLifePaidBy(ability, self);
        if (DepartureWatchValue.SacrificeLoses(self, gives, life)) return (int.MinValue, int.MinValue);
        var floored = life > 0 && self.LifeTotal - life < LifeFloor;
        var gain = SacrificeGain.OfAbility(ability, cost, self, players, eligible, out aim);
        if (gain == int.MinValue || (gain is not >= SacrificeGain.Win
                && (floored || SacrificeSituation.OpensALethalAttack(self, players, gives))))
            return (int.MinValue, int.MinValue);
        return (UnreadGain - life - given, gain - life - given);
    }

    private static IReadOnlyList<Permanent> InPaymentOrder(ISacrificeChoiceCost cost, IActivatedAbility ability, Player self) =>
        cost is SacrificeFilteredCost { ReturnSacrificedUnder: not null } ? cost.EligiblePermanents(self)
            : SacrificeTradePolicy.LeastValuableFirst(cost.EligiblePermanents(self), ability.Source);
}
