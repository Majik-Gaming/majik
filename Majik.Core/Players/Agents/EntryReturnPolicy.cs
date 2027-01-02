using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' one rule for a permanent whose own entry returns a permanent, to hand or from exile, or takes life, as it is
/// cast and as it is exiled and returned. Damage it must deal (CR 603.6a) is held while it could only hit the bot's own side,
/// or would take the bot's last life (CR 704.5a), and so is a permanent that takes it at its next step. Cast, for an entry that must return a permanent to hand (CR 400.3): with
/// nothing else to take, it takes itself and is cast again for nothing, so it is held. So is one that is sacrificed unless the
/// bot sacrifices something it lacks or would rather keep (CR 118.12a). One that targets any player's permanent
/// (CR 115.1) is held too while it could only take the bot's own, as <see cref="TargetedRemovalActivationPolicy"/> holds an
/// activation. Not a rule of the game: the cast stays legal (CR 601.2), only the bot does not propose it.
/// </summary>
public static class EntryReturnPolicy
{
    /// <summary>Whether <paramref name="self"/> should cast <paramref name="card"/> now. Cards this policy does not judge
    /// return true.</summary>
    public static bool WorthCasting(ICard card, Player self, GameContext ctx) => WorthCasting(card, self, ctx, free: false);

    internal static bool WorthCasting(ICard card, Player self, GameContext ctx, bool free, bool kicked = false)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(ctx);
        return CastJudge.OwnEntryCountersAreWorthCasting(ctx, card, free)
            && WorthEntry(card, self, ctx.AllPlayers, ctx, kicked: kicked) && CastJudge.RecurringDrawHasAim(ctx, card, free);
    }

    /// <summary>Whether <paramref name="self"/> gains by using the entry of <paramref name="permanent"/> again (CR 400.7). Not
    /// one that exiles and returns: two of them would answer each other for ever (CR 733.2). Nor one that can only take the
    /// bot's own to hand. An entry this policy does not judge returns true.</summary>
    public static bool WorthEnteringAgain(Permanent permanent, Player self, IReadOnlyList<Player> players) =>
        WorthEnteringAgain(permanent, self, players, null);

    private static bool WorthEnteringAgain(Permanent permanent, Player self, IReadOnlyList<Player> players, EntryValues? entries)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(players);
        foreach (var ability in permanent.EffectiveAbilities)
            if (EntryOf(ability) is { } entry && (entry.Effect is EffectDef.ExileThenReturn
                || entry.Effect.MustReturn(entry.Targets) is var (filter, _) && OnlyYours(filter))) return false;
        return WorthEntry(permanent, self, players, entries: entries);
    }

    private static readonly Regex EntersLine = new(@"\b(?:When|Whenever) (?<who>[^,.\n]+?) enters\b", RegexOptions.CultureInvariant);

    /// <summary>Whether a permanent has a useful entry to repeat as a new object (CR 400.7, 603.6a).</summary>
    public static bool HasEntryWorthRepeating(Permanent permanent, Player self, IReadOnlyList<Player> players) =>
        HasEntryWorthRepeating(permanent, self, players, null);

    // One decision on an unchanged board. An entry still being valued gets no repeat bonus if another
    // entry points back to it (CR 400.7, 603.6a). Reuse the completed answer across sibling choices.
    internal sealed class EntryValues(ICard? source)
    {
        private readonly Dictionary<Permanent, bool> _repeat = new(ReferenceEqualityComparer.Instance);

        internal bool Repeats(Permanent card, Player self, IReadOnlyList<Player> players)
        {
            if (ReferenceEquals(card, source)) return false;
            if (!_repeat.TryAdd(card, false)) return _repeat[card];
            return _repeat[card] = HasEntryWorthRepeating(card, self, players, this);
        }
    }

    private static bool HasEntryWorthRepeating(Permanent permanent, Player self, IReadOnlyList<Player> players, EntryValues? entries)
    {
        if (permanent.IsToken || permanent.Counters.Count(CounterType.PlusOnePlusOne) != 0) return false;
        var row = EmbeddedCardRepository.Shared.GetByName(permanent.Name);
        // CR 712.11: it returns with its front face up.
        var (name, words) = row?.Faces is [var front, ..] ? (front.Name, front.OracleText) : (permanent.Name, row?.OracleText);
        foreach (Match line in EntersLine.Matches(words ?? ""))
        {
            var who = line.Groups["who"].Value;
            if (who.StartsWith("this ", StringComparison.Ordinal) || who == name || who == name.Split(',')[0])
                return WorthEnteringAgain(permanent, self, players, entries);
        }
        return false;
    }

    /// <summary>Whether <paramref name="permanent"/> exiles and returns something at once as it enters.</summary>
    internal static bool ReturnsAsItEnters(Permanent permanent)
    {
        foreach (var ability in permanent.EffectiveAbilities)
            if (EntryOf(ability) is { } entry && ReturnsAsItEnters(entry)) return true;
        return false;
    }

    internal static bool ReturnsAsItEnters(TriggeredAbilityDef frame) => frame is
        { When: TriggerDef.EntersSelf, Effect: EffectDef.ExileThenReturn { When: ReturnTime.Now } };

    internal static int ImmediateEntryValue(Permanent card, Player owner, bool includeDraws = false)
    {
        var value = 0;
        foreach (var ability in card.Abilities)
        {
            if (EntryOf(ability) is not { } frame || !Asks(frame, card, owner)) continue;
            if (frame.Effect is EffectDef.Modal modal && owner.Game is { } game)
            {
                var view = new GameContext(owner, game.Players, owner, 0, null, game.Services.Stack);
                value += (int)(4 * Math.Max(0, ModeJudge.EntryModeWorth(view, card, modal)));
                continue;
            }
            value += (int)(4 * frame.Effect.DrawReplacementValue)
                + (frame.Effect.Intent.HasAny(SacrificeTradePolicy.HostileIntents) ? 3 : 0);
            if (includeDraws && frame.Effect is EffectDef.Draw { Count: QuantityDef.Fixed count })
                value += 4 * count.Value;
        }
        return value;
    }

    private static TriggeredAbilityDef? EntryOf(IAbility ability) => ability is TriggeredAbility
        { Program: Simulation.TriggerProgram.FrameProgram { Frame: { When: TriggerDef.EntersSelf } frame } } ? frame : null;

    // CR 603.6a, 704.5b. An explicit "or another" includes the entrant itself regardless of the
    // other objects' filter. The same mandatory entry instruction fires when a copy enters (CR 707.2).
    internal static int SelfEntryDraws(IAbility ability) =>
        ability is TriggeredAbility { MandatoryEntryEffect: { } entry, Definition.If: null }
            ? PairedDrawPolicy.FixedDraws(entry) : 0;

    internal static bool WorthEntry(ICard card, Player self, IReadOnlyList<Player> players, GameContext? casting = null,
        EntryValues? entries = null, bool kicked = false)
    {
        if (EntrySizePolicy.DiesAsItEnters(card, self)) return false;
        foreach (var ability in card.Abilities)
        {
            if (card is Permanent entrant && GroupRemovalPolicy.SweepAfterEntry(ability, kicked) is { } sweep && Asks(sweep, card, self)
                && !GroupRemovalPolicy.WorthEntering(sweep, entrant, self, players)
                && !(casting is not null && GroupRemovalPolicy.AttackKillsBefore(sweep, entrant, casting))) return false;
            if (TakesTheLastLifeEachTurn(ability, card, self)) return false;
            if (SelfEntryDraws(ability) is > 0 and var draws && draws > self.Zones.Library.Count
                && CombatHitValue.DrawWorth(self, self, draws, optional: false) < 0) return false;
            if (casting is not null && ability is TriggeredAbility { Definition: { Optional: false, If: null } trigger }
                && ReturnPricePolicy.HoldsRecurringReturn(trigger, casting)) return false;
            if (EntryOf(ability) is not { } frame || frame.Optional || !Asks(frame, card, self)) continue;
            if (frame.Effect is EffectDef.Modal modal && self.Game is { } game)
            {
                var view = new GameContext(self, players, self, 0, null, game.Services.Stack);
                if (!ModeJudge.MaySurviveEntryMode(view, card, modal, entries)) return false;
                continue;
            }
            if (frame.Effect.TakesLife() && LifePayment.IsLethal(self,
                    -frame.Effect.LifeChange(new LibraryTakeProbe(self, card, X: 0, Game: null, Targeted: []), self))) return false;
            if (frame.Effect is EffectDef.SkipTurns skip && SkipTurnWorth.LosesTheGame(self, players, skip.Count, card as Permanent)) return false;
            if (LosesItselfToItsPrice(frame.Effect, card, self)) return false;
            if (frame.Effect.MustDamage(frame.Targets) is { } aimed && HitsOnlyItsOwn(aimed, card, self, players)) return false;
            if (frame.Effect.MustReturn(frame.Targets) is not var (filter, needed)) continue;
            if (self.Game?.Services.Effects is not { } effects) continue;
            var scope = new LiveScope(null, self, effects);
            var (own, opposing) = (CouldPick(filter, card) ? 1 : 0, 0);
            foreach (var player in players)
                foreach (var held in player.Zones.Battlefield.CardsView)
                {
                    if (held is not Permanent permanent || !LiveDefinition.Picks(Selector.Permanents(filter), scope, permanent)) continue;
                    if (ReferenceEquals(player, self)) own++;
                    else if (SacrificeGain.CanTarget(permanent, self, card)) opposing++;
                }
            // "You control" takes one of the bot's own whatever happens: enough for that without the card itself.
            if (OnlyYours(filter) ? CouldPick(filter, card) && own <= needed : own > 0 && opposing < needed) return false;
        }
        return true;
    }

    // "When this creature enters, sacrifice it unless you sacrifice a Forest" (CR 118.12a): with nothing it can give up, or
    // only what is worth more, the bot would answer no and lose the card for nothing.
    private static bool LosesItselfToItsPrice(EffectDef effect, ICard card, Player self) =>
        effect is EffectDef.MayPay { Who: null, Otherwise: EffectDef.SacrificeSource } offer && card is Permanent entrant
        && !offer.Price.ShouldPayToKeep(entrant, self);

    // "At the beginning of your end step, you lose 3 life" (CR 603.2b, 704.5a): its next firing would lose the game.
    private static bool TakesTheLastLifeEachTurn(IAbility ability, ICard card, Player self) =>
        ability is TriggeredAbility { Definition: { When: TriggerDef.YourStep, Optional: false } frame } && frame.Effect.TakesLife()
        && Asks(frame, card, self) && LifePayment.IsLethal(self,
            -frame.Effect.LifeChange(new LibraryTakeProbe(self, card, X: 0, Game: null, Targeted: []), self));

    // CR 603.4: an intervening "if" that is false as the permanent enters makes no ability. The board is asked as it stands, so
    // what the entrant itself would add to a count is not seen; a condition of its cast (kicked, a gift) is false before it.
    private static bool Asks(TriggeredAbilityDef frame, ICard card, Player self) => frame.If switch
    {
        null => true,
        // The forecast already assumes this card has entered. On the stack its firing checks the exact object again.
        ConditionDef.SourceInZone(var zone) when frame.When is TriggerDef.EntersSelf => zone == ZoneType.Battlefield,
        var condition => card is Permanent permanent && condition.Holds(permanent, self),
    };

    // Entry damage with no opposing permanent or player to take it (CR 603.3d): it would be dealt to the bot's own side. Words
    // that name only the bot's own leave no choice of side, so the card is held only when it could only damage itself.
    private static bool HitsOnlyItsOwn(TargetSpec aimed, ICard card, Player self, IReadOnlyList<Player> players)
    {
        if (self.Game?.Services.Stack is not { } stack) return false;
        var now = new GameContext(self, players, self, turnNumber: 0, currentPhase: null, stack);
        // The card itself is judged by its words below: on the battlefield it is there already, in hand it is not.
        var others = TargetEvaluator.Candidates(aimed, now, new TargetChooser(self, card))
            .Where(candidate => !ReferenceEquals(candidate, card)).ToList();
        if (others.Any(candidate => candidate is Player player ? !ReferenceEquals(player, self)
                : candidate is Permanent permanent && !ReferenceEquals(permanent.Controller, self))) return false;
        var itself = aimed.Filter is ZoneSelector zone ? CouldPick(zone.Filter, card)
            : CurrentCharacteristics.HasType(card, CardType.Creature) || CurrentCharacteristics.HasType(card, CardType.Planeswalker);
        return aimed.Filter is ZoneSelector own && OnlyYours(own.Filter) ? itself && others.Count == 0
            : itself || others.Count > 0;
    }

    internal static bool OnlyYours(ObjectFilter filter) =>
        filter == ObjectFilter.YouControl || filter is ObjectFilter.And(var a, var b) && (OnlyYours(a) || OnlyYours(b));

    // Whether the card, once on the battlefield under its caster, could be one of the picks. A term not judged here counts as
    // one it meets, so the bot holds the card rather than return it.
    private static bool CouldPick(ObjectFilter filter, ICard card) => filter switch
    {
        ObjectFilter.And(var a, var b) => CouldPick(a, card) && CouldPick(b, card),
        ObjectFilter.Or(var a, var b) => CouldPick(a, card) || CouldPick(b, card),
        ObjectFilter.Not { A: ObjectFilter.HasCardType type } => !CurrentCharacteristics.HasType(card, type.Type),
        ObjectFilter.Not { A: ObjectFilter.HasColor color } => !CardColors.GetColors(card).Contains(color.Color),
        ObjectFilter.HasCardType type => CurrentCharacteristics.HasType(card, type.Type),
        ObjectFilter.HasCardSubtype subtype => CurrentCharacteristics.HasSubtype(card, subtype.Subtype),
        ObjectFilter.HasColor color => CardColors.GetColors(card).Contains(color.Color),
        ObjectFilter.WithKeyword with => TargetCandidateService.HasKeyword(card, with.Keyword),
        _ => filter != ObjectFilter.Other && filter != ObjectFilter.OpponentControls && filter != ObjectFilter.AnOpponentControls,
    };
}
