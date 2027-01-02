using Majik.Core.Cards;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class BorrowedCreatureTargets() : TargetChoice(76, 56)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request is ControlGiftTargetRequest gift)
        {
            var best = int.MinValue;
            object? picked = null;
            foreach (var candidate in gift.LegalCandidates)
            {
                if (gift.Recipient is { } recipient && candidate is Permanent target)
                    Consider(candidate, BorrowedCreaturePolicy.GiftValue(target, recipient, self));
                else if (candidate is Player player)
                    Consider(candidate, BorrowedCreaturePolicy.BestGift(gift.Subjects, player, self, gift.Together));
            }
            return picked is null ? null : best > 0 || gift.MinTargets > 0 ? [picked] : [];

            void Consider(object candidate, int value)
            {
                if (picked is not null && best >= value) return;
                picked = candidate;
                best = value;
            }
        }
        // A spell's request does not carry its effect. Without the instruction an untap in front ("untap target creature and
        // gain control of it") reads as a help, and the bot would take its own creature.
        var (effect, asked) = request.Effect is not null || request.CopyRetarget is not null ? (request.Effect, request.PrintedSlot ?? request.RequirementIndex)
            : request.LegalCandidates is [Permanent or Player, ..] ? TargetEffect.PlayerInstruction(game, request) : default;
        if (effect is not null && BorrowedCreaturePolicy.TradeSlot(effect) == asked)
            return request.LegalCandidates.OfType<Player>()
                .OrderByDescending(opponent => BorrowedCreaturePolicy.TradeGain(effect, game, opponent)).Take(1).ToArray();
        if (effect is null || BorrowedCreaturePolicy.ControlOf(effect)?.TargetSlot != asked) return null;
        return request.LegalCandidates
            .Select(candidate => (Candidate: candidate, Value: BorrowedCreaturePolicy.Worth(candidate, self, effect)))
            .OrderByDescending(choice => choice.Value)
            .Where((choice, index) => index < request.MinTargets || choice.Value > 0 && request.MinTargets == 0)
            .Take(request.MinTargets == 0 ? request.MaxTargets : request.MinTargets)
            .Select(choice => choice.Candidate).ToArray();
    }
}
