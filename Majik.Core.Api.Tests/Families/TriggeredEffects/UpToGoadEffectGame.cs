using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class UpToGoadEffectGame : TriggeredEffectGame
{
    internal const string Historical =
        "goad up to X target creatures, where X is the number of opponents you attacked this turn";

    internal override string Id => "up-to-goad";
    internal override (string Trigger, string Effect) Example => ("Whenever ~ attacks", Historical);
    internal override bool Aims => true;

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect is Historical or "goad up to one target creature" or UpToGoadInstructionGame.Fixed
            ? new(trigger, "target creature", 0, 0, [], null, 0, []) { Own = this }
            : null;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        Assert.Equal(firings > 0, game.Game.IsGoadedBy(you, Assert.Single(named)));
    }
}
