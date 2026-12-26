using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 101.4, 111.2–3. Every player creates the printed tokens with their own characteristics.</summary>
internal sealed class EachPlayerTokensEffectGame : TriggeredEffectGame
{
    private const string Creates = "each player creates ";
    private const string BlockingRestriction = " with \"This token can't block.\"";

    internal override string Id => "each-player-tokens";

    internal override (string Trigger, string Effect) Example =>
        ("At the beginning of your end step", Creates + "two 1/1 white Tribble creature tokens" + BlockingRestriction);

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        if (!effect.StartsWith(Creates, StringComparison.Ordinal)) return null;
        var cannotBlock = effect.EndsWith(BlockingRestriction, StringComparison.Ordinal);
        var body = cannotBlock ? effect[Creates.Length..^BlockingRestriction.Length] : effect[Creates.Length..];
        return TriggeredCreatureToken.Read("create " + body) is { } token
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, EachPlayersTokens = new(token, cannotBlock) }
            : null;
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named) =>
        words.EachPlayersTokens!.Before = game.Players.SelectMany(TokensOf).ToHashSet();

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var evidence = words.EachPlayersTokens!;
        SameSeats(was, now);
        foreach (var player in game.Players)
        {
            var made = TokensOf(player).Where(token => !evidence.Before.Contains(token)).ToArray();
            var expected = evidence.Token.Count * firings * (words.Doubler == player ? 2 : 1);
            evidence.Token.Compare(player, made, expected);
            Assert.All(made, token => Assert.Equal(evidence.CannotBlock, CombatAbilities.HasCantBlock(token)));
        }
    }

    private static IEnumerable<Permanent> TokensOf(Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken);
}

internal sealed record EachPlayerTokenEvidence(TriggeredCreatureToken Token, bool CannotBlock)
{
    internal HashSet<Permanent> Before { get; set; } = [];
}

internal sealed partial record TriggeredWords
{
    internal EachPlayerTokenEvidence? EachPlayersTokens { get; init; }
}
