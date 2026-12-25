using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The one bot policy for picking a card of its own hand to use for nothing: to cast without paying
/// (<see cref="BotIntent.CardAdvantage"/>), or to put onto the battlefield or imprint
/// (<see cref="BotIntent.CheatIntoPlay"/>, <see cref="BotIntent.Ramp"/>, <see cref="BotIntent.Buff"/>). The most valuable
/// card (<see cref="SacrificeTradePolicy.Value"/>) among those worth it; none when none is and the pick may be declined.
/// What is worth casting is each bot's own target judging, given as <c>wouldCast</c>. It reads only the chooser's own
/// hand and what every player sees.
/// </summary>
public static class HandPickPolicy
{
    private const BotIntent CastFree = BotIntent.CardAdvantage;
    private const BotIntent PutIn = BotIntent.CheatIntoPlay | BotIntent.Ramp | BotIntent.Buff;

    /// <summary>Whether a pick of one card of a hand is for using it.</summary>
    public static bool Judges(BotIntent intent) => intent.HasAny(CastFree | PutIn);

    /// <summary>The card to use, or null to use none.</summary>
    /// <param name="wouldCast">For a free cast: whether the bot would cast the card at this moment.</param>
    public static ICard? Pick(
        Player chooser, IReadOnlyList<ICard> candidates, bool optional, BotIntent intent,
        Func<GameContext, ICard, bool> wouldCast)
    {
        ArgumentNullException.ThrowIfNull(chooser);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(wouldCast);

        var game = Now(chooser, withDefinitions: intent.HasAny(CastFree));
        ICard? best = null, any = null;
        foreach (var card in candidates)
        {
            var value = SacrificeTradePolicy.Value(card);
            if (any is null || value > SacrificeTradePolicy.Value(any)) any = card;
            if (best is not null && value <= SacrificeTradePolicy.Value(best)) continue;
            if (game is not null && !(intent.HasAny(CastFree) ? wouldCast(game, card)
                    : !WastedPutIn(card) && EntryReturnPolicy.WorthCasting(card, chooser, game))) continue;
            best = card;
        }
        // CR 608.2d, 609.3: one that must be chosen is chosen however poor.
        return best ?? (optional ? null : any);
    }

    /// <summary>Whether a free cast of <paramref name="card"/> is worth making for a bot that reads a spell's targets from its
    /// data only: it has a use now, and no harmful target slot or group could reach the bot's own side alone.</summary>
    public static bool WouldCast(GameContext game, ICard card)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(card);
        var self = game.Self;
        if (!EntryReturnPolicy.WorthCasting(card, self, game) || WastedAtZero(card)) return false;
        if (game.SpellDefinitions?.Invoke(card, self) is not { } definition)
            return !CurrentTypes.HasType(card, CardType.Instant) && !CurrentTypes.HasType(card, CardType.Sorcery);
        // CR 107.3b: a free cast's X is 0.
        if (definition.HasVariableX && ManaCost.Parse(card.ManaCost ?? "").HasX
            && (CurrentTypes.HasType(card, CardType.Instant) || CurrentTypes.HasType(card, CardType.Sorcery))) return false;
        return TargetPoolDefaults.HasOpposingStackTarget(definition, game) && !HarmsOnlyItsOwn(definition, card, game);
    }

    /// <summary>CR 107.3b, 704.5f: a creature cast free has X 0 and, with no toughness of its own, dies.</summary>
    public static bool WastedAtZero(ICard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return card is Permanent permanent && CurrentTypes.IsCreature(card) && permanent.GetEffectiveToughness() <= 0
            && ManaCost.Parse(card.ManaCost ?? "").HasX;
    }

    // CR 107.3b: put in or imprinted, its X is 0: a creature that would die, or a spell copied with X 0.
    internal static bool WastedPutIn(ICard card) =>
        WastedAtZero(card) || ManaCost.Parse(card.ManaCost ?? "").HasX
        && (CurrentTypes.HasType(card, CardType.Instant) || CurrentTypes.HasType(card, CardType.Sorcery));

    /// <summary>The board as <paramref name="self"/> sees it while something resolves, with the game's spell definitions for
    /// a cast; null for a player in no game.</summary>
    private static GameContext? Now(Player self, bool withDefinitions)
    {
        if (self.Game is not { } game) return null;
        var resolve = withDefinitions ? SpellDefinitionResolverFactory.Create(game.Services.Cards, game.Services) : null;
        return new GameContext(self, game.Players, self, turnNumber: 0, currentPhase: null, game.Services.Stack)
        {
            SpellDefinitions = resolve is null ? null : (card, caster) => resolve(card, caster, game.Services.Stack),
        };
    }

    private static bool HarmsOnlyItsOwn(SpellDefinition definition, ICard card, GameContext game)
    {
        if (definition.Modes.Count > 0) return false;
        var self = game.Self;
        for (var slot = 0; slot < definition.TargetRequests.Count; slot++)
        {
            var request = definition.TargetRequests[slot];
            if (request.MinTargets <= 0) continue;
            var harmful = Harms(definition.Effect, slot)
                ?? request.Intent.HasAny(BotIntent.Removal | BotIntent.Burn);
            if (!harmful) continue;
            var candidates = TargetEvaluator.Candidates(request.Spec, game, new TargetChooser(self, card, SourceIsSpell: true));
            if (!candidates.Any(candidate => candidate switch
                {
                    Player player => !ReferenceEquals(player, self),
                    ICard held => !ReferenceEquals(held.Controller ?? held.Owner, self),
                    Majik.Core.Stack.IStackObject waiting => !ReferenceEquals(waiting.Controller, self),
                    _ => true,
                })) return true;
        }
        return HarmsOnlyItsOwnGroup(definition.Effect, game);
    }

    // What the spell's data says of the slot: harmful, not, or nothing.
    private static bool? Harms(EffectDef? effect, int slot)
    {
        if (effect is EffectDef.Sequence sequence)
        {
            foreach (var step in sequence.Steps)
                if (Harms(step, slot) is { } said) return said;
            return null;
        }
        return effect?.DescribeRecipientChange() is { Who: Affected.Target target } change && target.Slot == slot
            ? !change.Helps : null;
    }

    // A harmful group instruction that reaches none of the other side's permanents.
    private static bool HarmsOnlyItsOwnGroup(EffectDef? effect, GameContext game)
    {
        if (effect is EffectDef.Sequence sequence) return sequence.Steps.Any(step => HarmsOnlyItsOwnGroup(step, game));
        if (effect?.DescribeRecipientChange() is not { Helps: false, Who: Affected.Each each }) return false;
        var self = game.Self;
        return !game.AllPlayers.Any(player => !ReferenceEquals(player, self)
            && player.Zones.Battlefield.CardsView.OfType<Permanent>().Any(permanent => each.Includes(permanent, self)));
    }
}
