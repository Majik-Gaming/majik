using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DestroyDealerAndCreateTokensEffectGame : TriggeredEffectGame
{
    private const string Sentence = "destroy that creature. Create ";
    private const string Joined = "destroy that creature and create ";

    internal override string Id => "destroy-dealer-and-create-tokens";

    internal override (string Trigger, string Effect) Example =>
        (WatchedCombatDamageEventGame.HitsYou, Sentence + "a 1/1 white and black Spirit creature token with flying");

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        if (trigger != WatchedCombatDamageEventGame.HitsYou) return null;
        var prefix = effect.StartsWith(Sentence, StringComparison.Ordinal) ? Sentence
            : effect.StartsWith(Joined, StringComparison.Ordinal) ? Joined : null;
        return prefix is not null && TriggeredCreatureToken.Read("create " + effect[prefix.Length..]) is { } token
            ? new(trigger, "attacking creatures", 0, 0, [], null, 0, []) { Own = this, DealerTokens = new(token) }
            : null;
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named) =>
        words.DealerTokens!.Before = game.Players.SelectMany(Tokens).ToHashSet();

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        Assert.Equal(firings, named.Count);
        Assert.All(named, dealer => Assert.Equal(ZoneType.Graveyard, dealer.Zone));
        var evidence = words.DealerTokens!;
        foreach (var player in game.Players)
        {
            var count = player == you ? firings * evidence.Token.Count * (words.Doubler == you ? 2 : 1) : 0;
            evidence.Token.Compare(player, Tokens(player).Where(token => !evidence.Before.Contains(token)), count);
        }
    }

    private static IEnumerable<Permanent> Tokens(Player player) =>
        player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken);
}

internal sealed record DealerTokenEvidence(TriggeredCreatureToken Token)
{
    internal HashSet<Permanent> Before { get; set; } = [];
}

internal sealed partial record TriggeredWords
{
    internal DealerTokenEvidence? DealerTokens { get; init; }
}
