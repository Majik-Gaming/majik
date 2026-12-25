using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' policy for picking a card of its own hand to cast without paying (<see cref="BotIntent.CardAdvantage"/>), or a
/// land or an Equipment to put onto the battlefield (<see cref="BotIntent.Ramp"/>, <see cref="BotIntent.Buff"/>). The most
/// valuable card (<see cref="SacrificeTradePolicy.Value"/>) among those worth it, the first of equals (lands are equal); none
/// when none is and the pick may be declined. What is worth casting is <see cref="WouldCast"/>, to which a bot may add its
/// own judging; what is worth putting in is <see cref="HandEntryPolicy"/>'s rule. A card put in or imprinted
/// (<see cref="BotIntent.CheatIntoPlay"/>) is <see cref="HandEntryPolicy"/>'s. It reads only the chooser's own hand and what
/// every player sees.
/// </summary>
public static class HandPickPolicy
{
    private const BotIntent CastFree = BotIntent.CardAdvantage;
    private const BotIntent PutIn = BotIntent.Ramp | BotIntent.Buff;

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

        var casting = intent.HasAny(CastFree) ? Now(chooser) : null;
        ICard? best = null, any = null;
        foreach (var card in candidates)
        {
            var value = SacrificeTradePolicy.Value(card);
            if (any is null || value > SacrificeTradePolicy.Value(any)) any = card;
            if (best is not null && value <= SacrificeTradePolicy.Value(best)) continue;
            if (intent.HasAny(CastFree) ? casting is not null && !wouldCast(casting, card)
                    : !HandEntryPolicy.Worth(card)) continue;
            best = card;
        }
        // CR 608.2d, 609.3: one that must be chosen is chosen however poor.
        return best ?? (optional ? null : any);
    }

    /// <summary>Whether a free cast of <paramref name="card"/> is worth making, the rule both bots share: it has a use now, the
    /// sacrifice it still asks for (CR 118.9d) is worth it, and no required target or harmful group could only be on the
    /// wrong side.</summary>
    /// <param name="harms">What the bot reads of a target slot (card, request, slot, number of slots) that the spell's data
    /// says nothing of: harmful, helpful, or null when it can't say.</param>
    public static bool WouldCast(GameContext game, ICard card, Func<ICard, TargetRequest, int, int, bool?>? harms = null)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(card);
        var self = game.Self;
        if (!EntryReturnPolicy.WorthCasting(card, self, game) || WastedAtZero(card)) return false;
        if (CreatureSacrificeActivationPolicy.NetCast(card, alternative: null, offered: null, game) <= 0) return false;
        if (game.SpellDefinitions?.Invoke(card, self) is not { } definition)
            return !CurrentTypes.HasType(card, CardType.Instant) && !CurrentTypes.HasType(card, CardType.Sorcery);
        // CR 107.3b: a free cast's X is 0.
        if (definition.HasVariableX && ManaCost.Parse(card.ManaCost ?? "").HasX
            && (CurrentTypes.HasType(card, CardType.Instant) || CurrentTypes.HasType(card, CardType.Sorcery))) return false;
        return TargetPoolDefaults.HasOpposingStackTarget(definition, game)
            // CR 608.2b, 608.2g: what is resolving now, an opponent's included, is gone before the spell resolves.
            && !TargetPoolDefaults.AimsOnlyAtResolving(definition, game)
            && !OnlyReachesTheWrongSide(definition, card, game, harms)
            // CR 601.2c: nor fill a fixed number of targets with its own for less than the others lose.
            && RequiredTargetsPolicy.WorthCasting(definition, card, self, game, atLeast: 2);
    }

    /// <summary>CR 107.3b, 704.5f: a creature cast free has X 0 and, with no toughness of its own, dies.</summary>
    public static bool WastedAtZero(ICard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return card is Permanent permanent && CurrentTypes.IsCreature(card) && permanent.GetEffectiveToughness() <= 0
            && ManaCost.Parse(card.ManaCost ?? "").HasX;
    }

    /// <summary>The board as <paramref name="self"/> sees it while something resolves, with the game's spell definitions;
    /// null for a player in no game.</summary>
    private static GameContext? Now(Player self)
    {
        if (self.Game is not { } game) return null;
        var resolve = SpellDefinitionResolverFactory.Create(game.Services.Cards, game.Services);
        return new GameContext(self, game.Players, self, turnNumber: 0, currentPhase: null, game.Services.Stack)
        {
            SpellDefinitions = resolve is null ? null : (card, caster) => resolve(card, caster, game.Services.Stack),
        };
    }

    // Harm with only the bot's own to take it, or help with only the others'.
    private static bool OnlyReachesTheWrongSide(SpellDefinition definition, ICard card, GameContext game,
        Func<ICard, TargetRequest, int, int, bool?>? read)
    {
        if (definition.Modes.Count > 0) return false;
        var self = game.Self;
        var slots = definition.TargetRequests.Count;
        for (var slot = 0; slot < slots; slot++)
        {
            var request = definition.TargetRequests[slot];
            // Words that name only the bot's own leave no choice of side (the bot's creature in a fight).
            if (request.MinTargets <= 0 || request.Spec.Description.Contains("you control", StringComparison.OrdinalIgnoreCase)) continue;
            if ((Harms(definition.Effect, slot) ?? read?.Invoke(card, request, slot, slots)
                ?? (request.Intent.HasAny(BotIntent.Removal | BotIntent.Burn) ? true : null)) is not { } harmful) continue;
            var candidates = TargetEvaluator.Candidates(request.Spec, game, new TargetChooser(self, card, SourceIsSpell: true));
            if (!candidates.Any(candidate => IsOf(candidate, self) is not { } own || own != harmful)) return true;
        }
        return HarmsOnlyItsOwnGroup(definition.Effect, game);
    }

    // Whether the target is self's; null for a kind not known here.
    private static bool? IsOf(object target, Player self) => target switch
    {
        Player player => ReferenceEquals(player, self),
        ICard held => ReferenceEquals(held.Controller ?? held.Owner, self),
        Majik.Core.Stack.IStackObject waiting => ReferenceEquals(waiting.Controller, self),
        _ => null,
    };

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
