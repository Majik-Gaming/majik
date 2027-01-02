using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Uses hand size, which every player may know (CR 402.3). The hand's contents are private.</summary>
internal sealed class DiscardWorth() : CastHold(86, 86)
{
    internal static int For(Player self, Player recipient, int count)
    {
        if (recipient.HasLost) return 0;
        var losses = Math.Min(recipient.Zones.Hand.Count, count);
        return ContextOpponents.AreOpposed(self, recipient) ? losses : -losses;
    }

    internal static int ForGroup(GameContext game, DamagedPlayers group, int count) =>
        (group == DamagedPlayers.Each ? game.AllPlayers : ContextOpponents.Of(game.AllPlayers, game.Self))
            .Sum(player => For(game.Self, player, count));

    /// <summary>The announced X of "discards X cards" (CR 107.3a, 601.2b): no more than the fullest hand it can take from,
    /// so the rest of the mana stays. 0 when no X that can be paid takes a card, null for another spell.</summary>
    internal static int? ChooseX(GameContext game, ICard source, SpellDefinition definition, IAlternativeCost? alternative = null)
    {
        if (definition.Effect is not EffectDef.PlayersDiscard { ReadsAnnouncedX: true } discard) return null;
        var most = MostTaken(definition, discard, source, game);
        return most <= 0 ? 0 : AimedByXPolicy.FindX(game, source, definition, alternative, offered: null, fixedX: null,
            x => x > 0 && x <= most, most) ?? 0;
    }

    private static int MostTaken(SpellDefinition definition, EffectDef.PlayersDiscard discard, ICard source, GameContext game)
    {
        var players = discard.Who is Drawers.Target && definition.TargetRequests is [var target]
            ? TargetEvaluator.Candidates(target.Spec, game, new TargetChooser(game.Self, source, SourceIsSpell: true)).OfType<Player>()
            : discard.Who is Drawers.Each ? ContextOpponents.Of(game.AllPlayers, game.Self) : [];
        var count = discard.ForecastCount(game.Self, source);
        return players.Select(player => For(game.Self, player, count)).DefaultIfEmpty(0).Max();
    }

    internal static bool HoldsSpell(SpellDefinition definition, ICard source, GameContext game, IAlternativeCost? alternative = null)
    {
        if (HoldsRevealedHandSpell(definition, source, game)) return true;
        if (JoinedSpellValue(definition, source, game) is { } joined) return joined <= 0;
        if (definition.Effect is not EffectDef.PlayersDiscard { UnlessKind: null } discard) return false;
        if (ChooseX(game, source, definition, alternative) is { } x) return x == 0;
        var count = discard.ForecastCount(game.Self, source);
        if (discard.Who is Drawers.Target && definition.TargetRequests is [_])
            return MostTaken(definition, discard, source, game) <= 0;
        if (discard.Who is not Drawers.Each group) return discard.Who is Drawers.You;
        var benefit = ForGroup(game, group.Group, count);
        if (group.Group == DamagedPlayers.Each && source.Zone == ZoneType.Hand && game.Self.Zones.Hand.Count <= count)
            benefit++;
        return benefit <= 0;
    }

    internal static int? JoinedSpellValue(SpellDefinition? definition, ICard source, GameContext game)
    {
        if (definition?.Effect is not EffectDef.Instructions { HasNamedDiscard: true } joined
            || !SequenceWorth.Supports(joined)) return null;
        if (definition.TargetRequests.Count == 0) return SequenceWorth.Of(joined, game, source, null);
        if (definition.TargetRequests is not [var target]) return null;
        var best = target.MinTargets == 0 ? SequenceWorth.Of(joined, game, source, null) : 0;
        var chooser = new TargetChooser(game.Self, source, SourceIsSpell: true);
        foreach (var candidate in TargetEvaluator.Candidates(target.Spec, game, chooser))
            best = Math.Max(best, SequenceWorth.Of(joined, game, source, candidate));
        return best;
    }

    // CR 402.3, 115.6: a revealed-hand spell can take a card only from a nonempty hand. An optional benefit
    // can justify casting it if it has a friendly target. The hand's hidden types cannot affect the proposal.
    internal static bool HoldsRevealedHandSpell(SpellDefinition definition, ICard source, GameContext game)
    {
        if (definition.Effect is EffectDef.ChooseFromRevealedHand reveal) return !CanTakeFromHand(reveal);
        if (definition.Effect is not EffectDef.Sequence sequence
            || !sequence.Steps.Any(step => step is EffectDef.ChooseFromRevealedHand)) return false;

        foreach (var step in sequence.Steps)
        {
            if (step is EffectDef.ChooseFromRevealedHand hand)
            {
                if (CanTakeFromHand(hand)) return false;
                continue;
            }
            if (step.DescribeRecipientChange() is not { Helps: true, Who: Affected.Target { Slot: var slot, JoinedSource: null } }
                || slot >= definition.TargetRequests.Count || definition.TargetRequests[slot].MinTargets != 0)
                return false;
            if (HasTarget(slot, candidate => candidate switch
            {
                Permanent permanent when step is EffectDef.PutCounters placement
                    => CounterPlacementWorth.Project(permanent, game.Self, placement) > 0,
                ICard { Controller: { } controller } => !ContextOpponents.AreOpposed(game.Self, controller),
                Player player => !ContextOpponents.AreOpposed(game.Self, player),
                _ => true,
            })) return false;
        }
        return true;

        bool CanTakeFromHand(EffectDef.ChooseFromRevealedHand hand) =>
            HasTarget(hand.Slot, target => target is Player player && For(game.Self, player, 1) > 0);

        bool HasTarget(int slot, Func<object, bool> worthwhile)
        {
            if (slot >= definition.TargetRequests.Count) return true;
            var spec = definition.TargetRequests[slot].Spec;
            var chooser = new TargetChooser(game.Self, source, SourceIsSpell: true);
            return TargetEvaluator.AnyCandidate(spec, TargetEvaluator.Pool(spec, game, chooser), chooser, worthwhile);
        }
    }

    // CR 603.2, 704.5b: a mandatory draw can lose the game before the player gets priority again.
    // Count draws in either order with the discard, even when the player has no hand to discard.
    internal static int GroupDraw(EffectDef? effect)
    {
        if (effect is not EffectDef.Instructions { HasNamedDiscard: true } joined) return 0;
        var draws = 0;
        for (var i = 0; i < joined.Steps.Count; i++)
            if (joined.Steps[i] is EffectDef.PlayersDraw { Who: Drawers.Each { Group: DamagedPlayers.Each },
                MayDraw: false, Count: QuantityDef.Fixed count }) draws += count.Value;
        return draws;
    }

    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is { } definition && HoldsSpell(definition, cast.Card, cast.Game, cast.Alternative)) return true;
        var abilities = cast.Card.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is TriggeredAbility { MandatoryEntryEffect: { } entry, Definition.If: null }
                && GroupDraw(entry) is > 0 and var draws
                && CombatHitValue.DrawWorth(cast.Self, cast.Self, draws, optional: false) < 0) return true;
        return false;
    }
}
