using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Random;

namespace Majik.Core.Effects;

internal sealed record CoinDecisionContext(string Question, int Index, bool Keeping)
    : DecisionContext(DecisionReason.Modes, Question);

/// <summary>CR 705.1–3. Prepare a batch, collect calls, sample its coins, then keep and publish the results.</summary>
internal static class CoinFlipAction
{
    private sealed record CalledSlot(CoinFlipIntent Intent, CoinFace? Call);
    private readonly record struct PhysicalCoin(int Number, CoinFace Face);
    private sealed record SampledSlot(CalledSlot Slot, PhysicalCoin[] Coins);

    internal static ValueTask<ImmutableArray<CoinFlipResult>> ResolveAsync(
        ResolutionContext resolution, IReadOnlyList<CoinFlipIntent> slots, string sourceName) =>
        slots.Count == 0 ? ValueTask.FromResult(ImmutableArray<CoinFlipResult>.Empty) : ResolveBatchAsync(resolution, slots, sourceName);

    private static async ValueTask<ImmutableArray<CoinFlipResult>> ResolveBatchAsync(
        ResolutionContext resolution, IReadOnlyList<CoinFlipIntent> slots, string sourceName)
    {
        var replacements = slots[0].Flipper.Game?.Services.Replacements;
        var prepared = new List<CoinFlipIntent>(slots.Count);
        foreach (var slot in slots)
        {
            if (slot.Flipper.HasLost) continue;
            var intent = replacements?.Has<CoinFlipIntent>() == true
                ? await replacements.ApplyAsync(slot, resolution).ConfigureAwait(false) : slot;
            if (intent is not null) prepared.Add(intent);
        }

        var called = new List<CalledSlot>(prepared.Count);
        foreach (var intent in prepared)
        {
            if (intent.Flipper.HasLost) continue;
            var call = intent.Called
                ? (CoinFace?)await ChooseAsync(resolution, intent, sourceName, "Call heads or tails.",
                    ["Heads", "Tails"]).ConfigureAwait(false) : null;
            if (!intent.Flipper.HasLost) called.Add(new(intent, call));
        }

        var sampled = new List<SampledSlot>(called.Count);
        foreach (var slot in called)
        {
            if (slot.Intent.Flipper.HasLost) continue;
            var random = GameRandomRegistry.ForPublic(slot.Intent.Flipper);
            var coins = new PhysicalCoin[slot.Intent.PhysicalCount];
            for (var i = 0; i < coins.Length; i++)
            {
                var face = slot.Intent.ForcedFace ?? (random.FlipCoin() ? CoinFace.Heads : CoinFace.Tails);
                coins[i] = new(i + 1, face);
            }
            sampled.Add(new(slot, coins));
        }

        var results = ImmutableArray.CreateBuilder<CoinFlipResult>(sampled.Count);
        string? visible = null;
        foreach (var sample in sampled)
        {
            var (intent, call) = sample.Slot;
            if (intent.Flipper.HasLost) continue;
            var coins = sample.Coins;
            if (coins.Length > 1)
            {
                visible ??= string.Join("; ", sampled.Select(s =>
                    $"{s.Slot.Intent.Flipper.Name}, flip {s.Slot.Intent.Index + 1}: "
                    + string.Join(", ", s.Coins.Select(Label))));
                // Reduce the pairs from the last replacement first. A survivor keeps its original coin number.
                for (var count = coins.Length; count > 1 && !intent.Flipper.HasLost; count /= 2)
                for (var i = 0; i < count && !intent.Flipper.HasLost; i += 2)
                {
                    var keep = await ChooseAsync(resolution, intent, sourceName,
                        $"Keep one of the two coins. {visible}", [Label(coins[i]), Label(coins[i + 1])],
                        keeping: true).ConfigureAwait(false);
                    coins[i / 2] = coins[i + keep];
                }
            }
            if (intent.Flipper.HasLost) continue;
            var face = coins[0].Face;
            results.Add(new(intent, call, face, intent.ForcedWin ?? (call is { } side ? side == face : null)));
        }

        var kept = results.Where(result => !result.Intent.Flipper.HasLost).ToImmutableArray();
        if (kept.IsEmpty) return kept;
        Publish(kept);
        return kept;
    }

    private static async ValueTask<int> ChooseAsync(ResolutionContext resolution, CoinFlipIntent intent,
        string sourceName, string prompt, IReadOnlyList<string> labels, bool keeping = false)
    {
        var player = intent.Flipper;
        if (resolution.DecisionsOf(player) is not { } decisions) return 0;
        var question = new ChooseOption(player, new CoinDecisionContext(
            $"Flip {intent.Index + 1}. {prompt}", intent.Index, keeping)
        {
            View = resolution.Game?.AsSeenBy(player),
            SourceName = sourceName,
            Origin = ChoiceOrigin.EachPlayer,
        }, labels);
        var answer = await decisions.Ask(question, resolution.Ct).ConfigureAwait(false);
        return answer is { Count: > 0 } ? answer[0] : 0;
    }

    private static void Publish(ImmutableArray<CoinFlipResult> results)
    {
        var batch = LogicalClockScope.Current.NextOrder();
        var published = new Dictionary<Player, bool>();
        foreach (var result in results)
        {
            var player = result.Intent.Flipper;
            var first = !published.TryGetValue(player, out var firstThisTurn);
            if (first)
            {
                firstThisTurn = player.Game?.Services.TurnState.RecordCoinFlip(player.Id) ?? true;
                published.Add(player, firstThisTurn);
            }
            EventBusRegistry.Get(player)?.Publish(new CoinFlippedEvent(batch, result, first, firstThisTurn));
        }
    }

    private static string Label(PhysicalCoin coin) => $"Coin {coin.Number}: {coin.Face}";
}
