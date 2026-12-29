using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>Uses hand size, which every player may know (CR 402.3). The hand's contents are private.</summary>
internal static class DiscardWorth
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

    internal static bool HoldsSpell(SpellDefinition definition, ICard source, GameContext game)
    {
        if (definition.Effect is not EffectDef.PlayersDiscard { UnlessKind: null } discard) return false;
        var count = discard.EstimatedCount;
        if (discard.Who is Drawers.Target && definition.TargetRequests is [var target])
            return !TargetEvaluator.Candidates(target.Spec, game, new TargetChooser(game.Self, source, SourceIsSpell: true))
                .OfType<Player>().Any(player => For(game.Self, player, count) > 0);
        if (discard.Who is not Drawers.Each group) return discard.Who is Drawers.You;
        var benefit = ForGroup(game, group.Group, count);
        if (group.Group == DamagedPlayers.Each && source.Zone == ZoneType.Hand && game.Self.Zones.Hand.Count <= count)
            benefit++;
        return benefit <= 0;
    }
}

internal sealed class HoldDiscardWithoutGain() : CastHold(86, 86)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Definition is { } definition && DiscardWorth.HoldsSpell(definition, cast.Card, cast.Game);
}
