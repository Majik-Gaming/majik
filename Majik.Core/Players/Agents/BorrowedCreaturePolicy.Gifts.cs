using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

public static partial class BorrowedCreaturePolicy
{
    internal static EffectDef.GainControl? GiftOf(EffectDef? effect)
    {
        if (effect is EffectDef.GainControl { Recipient: Drawers.Target } gift) return gift;
        if (effect is EffectDef.Sequence sequence)
            foreach (var step in sequence.Steps)
                if (GiftOf(step) is { } found) return found;
        return null;
    }

    private static int GiftGain(EffectDef.GainControl gift, EffectDef effect, GameContext game, ICard source,
        IReadOnlyList<TargetSpec> targets, bool spell)
    {
        var playerSlot = ((Drawers.Target)gift.Recipient).Slot;
        if ((uint)playerSlot >= (uint)targets.Count) return 0;
        var chooser = new TargetChooser(game.Self, source, SourceIsSpell: spell);
        var recipients = TargetEvaluator.Candidates(targets[playerSlot], game, chooser);
        IReadOnlyList<object> subjects = gift.TargetSlot is { } slot && (uint)slot < (uint)targets.Count
            ? TargetEvaluator.Candidates(targets[slot], game, chooser)
            : gift.Who is Affected.ThisObject && source is Permanent permanent ? [permanent] : [];
        if (recipients.Count == 0 || subjects.Count == 0) return 0;

        var best = int.MinValue;
        foreach (var candidate in subjects)
            if (candidate is Permanent target)
                foreach (var player in recipients)
                    if (player is Player recipient) best = Math.Max(best, GiftValue(target, recipient, game.Self));
        if (best == int.MinValue || effect is not EffectDef.Sequence sequence) return best;

        // The draw before a gift still happens if giving the source away would cost board value (CR 608.2c).
        foreach (var step in sequence.Steps)
            if (step is EffectDef.Draw { Count: QuantityDef.Fixed draw })
            {
                var count = PairedDrawPolicy.Expected(game.Self, draw.Value);
                if (PairedDrawPolicy.Decks(game.Self, count)) return int.MinValue;
                best += count * 5;
            }
        return best;
    }

    internal static int GiftValue(Permanent target, Player recipient, Player self)
    {
        if (target.Controller is not { } holder || !target.IsPresentOnBattlefield) return int.MinValue;
        if (holder == recipient) return 0;

        var upkeepLoss = 0;
        foreach (var ability in target.Abilities)
            if (ability is TriggeredAbility { Definition: { Optional: false, If: null } definition })
                upkeepLoss += StandingGrantPolicy.UpkeepHarm(definition);
        var value = SacrificeTradePolicy.GiveUpValue(target) - 4 * upkeepLoss;
        return BoardValue(recipient) - BoardValue(holder);

        // The upkeep trigger follows the new controller (CR 109.5, 603.3a).
        int BoardValue(Player player)
        {
            var adjusted = LifePayment.IsLethal(player, upkeepLoss) ? Math.Min(value, -40) : value;
            return ContextOpponents.AreOpposed(self, player) ? -adjusted : adjusted;
        }
    }
}

internal sealed record ControlGiftTargetRequest(TargetRequest Request, IReadOnlyList<object> Subjects, Player? Recipient)
    : TargetRequest(Request);
