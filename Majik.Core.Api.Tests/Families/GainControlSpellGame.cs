using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class GainControlSpellGame : BoardSpellGame
{
    internal const string Partition = "gain-control";

    internal override string Row => Partition;
    internal override string Words => "gain control of target creature with mana value X or less";
    internal override bool SharesItsBoardWithMutants => true;
    internal override IEnumerable<string> OtherWords =>
    [
        "gain control of its controller",
        "gain control of target creature with mana value X or less forever",
        "gain control of target creature until your next turn",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var lesser = (Permanent)Put(game, foe, "Grizzly Bears");
        var exact = (Permanent)Put(game, foe, "Hill Giant");
        if (words.Contains("mana value X", StringComparison.Ordinal))
            exact = (Permanent)Put(game, foe, "Filigree Familiar");
        var greater = (Permanent)Put(game, foe, "Craw Wurm");
        var artifact = (Permanent)Put(game, foe, "Darksteel Myr");
        var black = (Permanent)Put(game, foe, "Vampire Nighthawk");
        var land = (Permanent)Put(game, foe, "Forest");
        var bounded = words.Contains("mana value X", StringComparison.Ordinal);
        var atMost = words.Contains("or less", StringComparison.Ordinal);
        var picked = bounded && !atMost ? exact : lesser;
        List<object> legal = words.Contains("power 2 or less", StringComparison.Ordinal) ? [lesser, artifact, black]
            : words.Contains("monocolored creature", StringComparison.Ordinal) ? [lesser, exact, greater, black]
            : words.Contains("nonartifact, nonblack creature", StringComparison.Ordinal) ? [lesser, exact, greater]
            : !bounded ? [lesser, exact, greater, artifact, black]
            : atMost ? [lesser, exact, artifact, black] : [exact, artifact, black];
        picked.Tap();
        var winner = casters[0];

        return new Board(() => $"{picked.Controller!.Id} {picked.IsTapped} {picked.HasEffectiveKeyword("Haste")}",
            $"{winner.Id} True False")
        {
            Chosen = [picked],
            Named = legal,
            Then = () =>
            {
                game.Services.Effects.ExpireEndOfTurn();
                // CR 611.2a: with no stated duration this grant survives cleanup. The chosen object stays tapped.
                Assert.Same(foe, picked.Owner);
                Assert.Same(foe, land.Controller);
                Assert.Same(foe, picked == lesser ? exact.Controller : lesser.Controller);
                Assert.Same(foe, greater.Controller);
                return Task.CompletedTask;
            },
        };
    }
}
