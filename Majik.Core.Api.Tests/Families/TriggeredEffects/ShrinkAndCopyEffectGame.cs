using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"target creature defending player controls gets -3/-0 until end of turn, then create a token that's a copy of
/// ~." (CR 508.5, 608.2b, 608.2c, 707.2): one opposing creature shrinks and the source is copied once for each firing.</summary>
internal sealed class ShrinkAndCopyEffectGame : TriggeredEffectGame
{
    private const string Words = "target creature defending player controls gets -3/-0 until end of turn, "
        + "then create a token that's a copy of ~";

    // The creatures and tokens before the ability resolves, and the creatures as each look found them.
    private static readonly ConditionalWeakTable<TestGame, Dictionary<Permanent, int>> Before = [];
    private static readonly ConditionalWeakTable<TestGame, HashSet<Permanent>> Tokens = [];
    private static readonly ConditionalWeakTable<TestGame, Dictionary<Permanent, int>> Seen = [];

    private static readonly ConditionalWeakTable<TestGame, HashSet<Permanent>> Aimed = [];

    internal override string Id => "shrink-and-copy";

    internal override (string Trigger, string Effect) Example => ("Whenever ~ attacks", Words);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect == Words ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this } : null;

    // The first legal target: the engine offers only creatures of the defending player, which Check confirms.
    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        game.Script(you).OtherTargets = aim =>
        {
            Aimed.GetValue(game, _ => []).Add((Permanent)aim.LegalCandidates[0]);
            return [aim.LegalCandidates[0]];
        };

    internal override bool Judges(TestGame game, Permanent permanent) =>
        Aimed.TryGetValue(game, out var aimed) && aimed.Contains(permanent);

    private static IEnumerable<Permanent> Board(TestGame game) =>
        game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards().OfType<Permanent>());

    private static Dictionary<Permanent, int> Powers(TestGame game) =>
        Board(game).OfType<Creature>().ToDictionary(c => (Permanent)c, c => c.GetEffectivePower());

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        Before.AddOrUpdate(game, Powers(game));
        Tokens.AddOrUpdate(game, [.. Board(game).Where(p => p.IsToken)]);
    }

    internal override void Observe(TestGame game) => Seen.AddOrUpdate(game, Powers(game));

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named, Snapshot was,
        Snapshot now, int firings)
    {
        SameSeats(was, now);
        Assert.True(Before.TryGetValue(game, out var before) && Seen.TryGetValue(game, out _) && Tokens.TryGetValue(game, out _));
        Seen.TryGetValue(game, out var after);
        Tokens.TryGetValue(game, out var there);
        var made = Board(game).Where(p => p.IsToken && !there!.Contains(p)).ToList();
        var shrunk = before!.Where(c => after!.TryGetValue(c.Key, out var power) && power != c.Value).ToList();
        Assert.Equal(firings * (words.Doubler == you ? 2 : 1), made.Count);
        Assert.All(made, token => Assert.Same(you, token.Controller));
        Assert.All(named, source => Assert.All(made, token => Assert.Equal(source.Name, token.Name)));
        if (firings == 0)
        {
            Assert.Empty(shrunk);
            return;
        }

        var target = Assert.Single(shrunk);
        Assert.NotSame(you, target.Key.Controller);
        Assert.Equal(target.Value - 3 * firings, after![target.Key]);
    }
}
