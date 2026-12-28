using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Stack;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' one judgement of an instruction that discards their whole hand without asking and then draws
/// (<see cref="EffectDef.DiscardThenDrawThatMany"/>, CR 608.2c, 701.9a): asked before the cast, the kicker, the mode and
/// the activation, and for the opponent whose hand is counted. A question ("you may discard your hand") asks the same
/// <see cref="DiscardForDrawPolicy"/>. Only the bot's own hand and public counts are read (CR 402.3).
/// </summary>
public static class HandRedrawPolicy
{
    /// <summary>What the redraw gains the bot in cards it can use: negative when it throws away more than it draws, null when
    /// it can't make the draws. <paramref name="source"/> leaves the hand first and is not counted.</summary>
    internal static int? Gain(GameContext game, ICard source, EffectDef.DiscardThenDrawThatMany redraw,
        IReadOnlyList<TargetSpec> targets, bool entering = false)
    {
        if (redraw.DrawCount is not QuantityDef.TargetHandSize { Slot: var slot } || (uint)slot >= (uint)targets.Count)
            return GainNaming(game, source, redraw, named: null, entering);
        int? best = null;
        var chooser = new TargetChooser(game.Self, source, SourceIsSpell: source is not Permanent);
        foreach (var candidate in TargetEvaluator.Candidates(targets[slot], game, chooser))
            if (candidate is Player player && GainNaming(game, source, redraw, player, entering) is { } gain
                && !(best >= gain))
                best = gain;
        return best;
    }

    private static int? GainNaming(GameContext game, ICard source, EffectDef.DiscardThenDrawThatMany redraw,
        Player? named, bool entering) =>
        DiscardForDrawPolicy.RedrawGain(game.Self, redraw.CardsTakenFromLibrary(
            new LibraryTakeProbe(game.Self, source, X: 0, game, named is null ? [] : [named]) { Entering = entering },
            game.Self), source);

    /// <summary>Whether <paramref name="effect"/> has no such instruction or its redraw is worth making. Beside another
    /// instruction an empty hand, which loses nothing, is no reason to wait.</summary>
    internal static bool WorthDoing(GameContext game, ICard source, EffectDef? effect, IReadOnlyList<TargetSpec> targets,
        bool entering = false)
    {
        if (effect?.WholeHandRedraw() is not { } redraw) return true;
        if (effect is EffectDef.Sequence && game.Self.Zones.Hand.CardsView.All(card => ReferenceEquals(card, source))) return true;
        return Gain(game, source, redraw, targets, entering) is > 0;
    }

    internal static bool WorthDoing(GameContext game, ICard source, EffectDef? effect, IReadOnlyList<TargetRequest> requests) =>
        effect?.WholeHandRedraw() is null || WorthDoing(game, source, effect, [.. requests.Select(static request => request.Spec)]);

    /// <summary>The same of an activated or loyalty ability.</summary>
    public static bool WorthActivating(IAbility ability, GameContext game) => ability switch
    {
        ActivatedAbility { Source: ICard source, Definition: ActivatedAbilityDef frame } =>
            WorthDoing(game, source, frame.Effect, frame.Targets),
        LoyaltyAbility loyalty => WorthDoing(game, loyalty.Source, loyalty.DefinedEffect, loyalty.TargetRequests),
        _ => true,
    };

    /// <summary>The opponent whose hand is counted: the one the redraw gains the most by; null for any other request.</summary>
    public static IReadOnlyList<object>? Pick(GameContext game, TargetRequest request)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(request);
        if (request.CopyRetarget is not null) return null;
        var (effect, slot) = TargetEffect.PlayerInstruction(game, request);
        if (effect?.WholeHandRedraw() is not { DrawCount: QuantityDef.TargetHandSize counted } || counted.Slot != slot)
            return null;
        // Of a cast the card is out of the hand by then (CR 601.2a).
        var casting = game.Stack.BeingCast.LastOrDefault(cast => ReferenceEquals(cast.Caster, game.Self))?.Card;
        IReadOnlyList<object> candidates = request.LegalCandidates;
        if (candidates.Count == 0 || request.CandidatesSynthesized)
        {
            if (casting is null) return null;
            candidates = TargetEvaluator.Candidates(request.Spec, game, new TargetChooser(game.Self, casting, SourceIsSpell: true));
        }
        Player? best = null;
        (int Gain, int Cards) most = default;
        foreach (var candidate in candidates)
        {
            if (candidate is not Player { HasLost: false } player) continue;
            var cards = player.Zones.Hand.Count;
            // Of equal gains the bigger hand; with no redraw it can make, the one that takes the fewest cards.
            var worth = DiscardForDrawPolicy.RedrawGain(game.Self, cards, casting) is { } gain
                ? (gain, cards) : (int.MinValue, -cards);
            if (best is not null && worth.CompareTo(most) <= 0) continue;
            (best, most) = (player, worth);
        }
        return best is null ? null : [best];
    }
}
