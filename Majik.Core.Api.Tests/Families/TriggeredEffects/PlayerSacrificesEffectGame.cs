using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"[who] sacrifices ... of their choice" of a triggered line that the whole-card games play (CR 701.21a). Which
/// seat "that player" and "its controller" are is the instruction rows' to prove: here one seat gives, and the others
/// nothing.</summary>
internal sealed class PlayerSacrificesEffectGame : TriggeredEffectGame
{
    internal override string Id => "player-sacrifices";
    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "each player sacrifices a creature of their choice");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        SacrificeInstructionGame.Read(effect) is not null
            ? new(trigger, "~", 0, 0, [], null, 0, [])
            {
                Own = this, OwnWords = effect, Optional = effect.StartsWith("you may ", StringComparison.Ordinal),
            }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var read = SacrificeInstructionGame.Read(words.OwnWords!)!;
        // A line about deaths fires once for each of many departures.
        foreach (var seat in game.Players)
            SacrificeInstructionGame.Feed(game, seat, SacrificeInstructionGame.Fodder(read.Kind), 24, read.Count);
        if (!read.Who.StartsWith("target ", StringComparison.Ordinal)) return;
        for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([InstructionGame.Opponent(game, you)]);
    }

    internal override bool ChangesUnnamed(Permanent permanent) =>
        permanent.Name is "Runeclaw Bear" or "Darksteel Citadel" or "Rhystic Study" or "Mind Stone";

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var read = SacrificeInstructionGame.Read(words.OwnWords!)!;
        var fodder = SacrificeInstructionGame.Fodder(read.Kind);
        var lost = game.Players.Select((_, i) => now[i].Graveyard.Count(name => name == fodder)
            - was[i].Graveyard.Count(name => name == fodder)).ToArray();
        if (read.Who is "that player" or "its controller" or "that creature's controller" or "defending player" or "target player" or "target opponent")
        {
            Assert.Equal(firings * read.Count, lost.Sum());
            Assert.True(lost.Count(count => count > 0) <= 1, "one player gives");
            return;
        }
        for (var i = 0; i < game.Players.Count; i++)
            Assert.Equal(read.Names(game.Players[i], you, null) ? firings * read.Count : 0, lost[i]);
    }
}
