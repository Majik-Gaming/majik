using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 111.3, 608.2h. Count the objects the trigger names as it resolves and create one batch.</summary>
internal sealed class CountedCreatureBatchEffectGame : TriggeredEffectGame
{
    private const string Start = "create X ";
    private const string Where = ", where X is ";

    internal override string Id => "counted-creature-batch";
    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "create X 1/1 red Officer creature tokens, where X is the number of differently named lands you control");

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        if (DeathTokenBatchEffectGame.ReadBatch(effect) is not null || ReadBatch(effect) is not { } batch) return null;
        return new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, CountedCreatureBatch = batch };
    }

    private static CountedCreatureBatchEvidence? ReadBatch(string effect)
    {
        if (!effect.StartsWith(Start, StringComparison.Ordinal)) return null;
        var where = effect.IndexOf(Where, StringComparison.Ordinal);
        if (where < 0 || CountedWords.Of("draw cards equal to " + effect[(where + Where.Length)..], readsDistinctNames: true)
            is not { } amount) return null;
        var body = effect[Start.Length..where];
        const string tapped = "tapped ";
        var entersTapped = body.StartsWith(tapped, StringComparison.Ordinal);
        if (entersTapped) body = body[tapped.Length..];
        return TriggeredCreatureToken.Read("create two " + body) is { } token ? new(amount, token, entersTapped) : null;
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        words.CountedCreatureBatch!.Amount.Arrange(game);

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named) =>
        words.CountedCreatureBatch!.Before = DeathTokenBatchEffectGame.Tokens(game).ToHashSet();

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var batch = words.CountedCreatureBatch!;
        var (amount, token, tapped) = batch;
        var created = DeathTokenBatchEffectGame.Tokens(game).Where(permanent => !batch.Before.Contains(permanent)).ToHashSet();
        var count = amount.Count(game, you, named.FirstOrDefault(), excluded: created);
        token.Compare(you, created, count * firings * (words.Doubler == you ? 2 : 1));
        var replacementTaps = game.Players.Any(player => player != you
            && player.Zones.Battlefield.CardsView.Any(card => card.Name == "Thalia, Heretic Cathar"));
        Assert.All(created, permanent => Assert.Equal(tapped || replacementTaps, permanent.IsTapped));
    }
}

internal sealed record CountedCreatureBatchEvidence(CountedWords Amount, TriggeredCreatureToken Token, bool Tapped)
{
    internal HashSet<Permanent> Before { get; set; } = [];
}

internal sealed partial record TriggeredWords
{
    internal CountedCreatureBatchEvidence? CountedCreatureBatch { get; init; }
}
