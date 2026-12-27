using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CreatedTokenHasteEffectGame : TriggeredEffectGame
{
    private static readonly string[] Grants =
    [
        ". It gains haste until end of turn",
        ". That token gains haste until end of turn",
    ];

    internal override string Id => "created-token-haste";
    internal override (string Trigger, string Effect) Example => ("At the beginning of combat on your turn",
        "create a 1/1 colorless Thopter artifact creature token with flying" + Grants[1]);

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        var grant = Grants.FirstOrDefault(text => effect.EndsWith(text, StringComparison.Ordinal));
        return grant is not null && TriggeredCreatureToken.Read(effect[..^grant.Length]) is { Count: 1 } token
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, CreatedTokenHaste = new(token) }
            : null;
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named) =>
        words.CreatedTokenHaste!.Before = game.Players.SelectMany(TokensOf).ToHashSet();

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var evidence = words.CreatedTokenHaste!;
        SameSeats(was, now);
        foreach (var player in game.Players)
        {
            var made = TokensOf(player).Where(token => !evidence.Before.Contains(token)).ToArray();
            var expected = player == you ? firings * (words.Doubler == you ? 2 : 1) : 0;
            evidence.Token.Compare(player, made, expected);
            Assert.All(made, token => Assert.True(CombatAbilities.HasHaste(token)));
        }
    }

    private static IEnumerable<Permanent> TokensOf(Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken);
}

internal sealed record CreatedTokenHasteEvidence(TriggeredCreatureToken Token)
{
    internal HashSet<Permanent> Before { get; set; } = [];
}

internal sealed partial record TriggeredWords
{
    internal CreatedTokenHasteEvidence? CreatedTokenHaste { get; init; }
}
