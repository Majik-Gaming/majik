using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Effects;
using Majik.Core.Layers;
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

    internal static int GiftGain(EffectDef.GainControl gift, EffectDef effect, GameContext game, ICard source,
        IReadOnlyList<TargetSpec> targets, bool spell)
    {
        var playerSlot = ((Drawers.Target)gift.Recipient).Slot;
        if ((uint)playerSlot >= (uint)targets.Count) return 0;
        var chooser = new TargetChooser(game.Self, source, SourceIsSpell: spell);
        var recipients = TargetEvaluator.Candidates(targets[playerSlot], game, chooser);
        IReadOnlyList<object> subjects = gift.TargetSlot is { } slot && (uint)slot < (uint)targets.Count
            ? TargetEvaluator.Candidates(targets[slot], game, chooser)
            : GiftSubjects(gift, game, source);
        if (recipients.Count == 0 || subjects.Count == 0) return 0;

        var best = int.MinValue;
        foreach (var player in recipients)
            if (player is Player recipient)
                best = Math.Max(best, BestGift(subjects, recipient, game.Self, gift.Who is Affected.Each));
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

    internal static IReadOnlyList<object> GiftSubjects(EffectDef.GainControl gift, GameContext game, ICard? source) =>
        gift.Who is Affected.Each group
            ? [.. GroupSubjects(group, game, source)] : source is Permanent permanent && gift.Who is Affected.ThisObject
                ? [permanent] : [];

    internal static int BestGift(IReadOnlyList<object> subjects, Player recipient, Player self, bool together)
    {
        var value = together ? 0 : int.MinValue;
        foreach (var subject in subjects)
            if (subject is Permanent { IsPresentOnBattlefield: true } permanent)
            {
                var gain = GiftValue(permanent, recipient, self);
                value = together ? value + gain : Math.Max(value, gain);
            }
        return value;
    }

    internal static int GiftValue(Permanent target, Player recipient, Player self)
    {
        if (target.Controller is not { } holder || !target.IsPresentOnBattlefield) return int.MinValue;
        if (holder == recipient)
        {
            holder = LastingHolder(target) ?? holder;
            if (holder == recipient) return 0;
        }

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

    // A later indefinite grant keeps a borrowed permanent after its temporary grant expires (CR 613.7).
    private static Player? LastingHolder(Permanent target)
    {
        if (target.ActiveEffects is not { } effects || effects.ControlOn(target) is not { Count: > 0 } grants) return null;
        DefinedEffect? latest = null;
        Player? baseline = null;
        foreach (var grant in grants)
        {
            baseline ??= grant.Control?.WithoutThisLayer;
            if (grant.Def.Duration == DurationDef.Indefinite && grant.IsLive() && grant.NamedPlayer is { HasLost: false }
                && (latest is null || latest.Timestamp < grant.Timestamp)) latest = grant;
        }
        return latest?.NamedPlayer ?? baseline;
    }
}

internal sealed record ControlGiftTargetRequest(TargetRequest Request, IReadOnlyList<object> Subjects, Player? Recipient, bool Together = false)
    : TargetRequest(Request);
