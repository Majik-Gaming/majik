using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TargetLifeLossEffectGame : TriggeredEffectGame
{
    internal override string Id => "target-life-loss";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", "target opponent loses 2 life");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        InstructionGame.Read(effect) is { } instruction
        && (instruction.TargetsPlayer || instruction.IsEachLoss || instruction.IsGain)
        && !effect.StartsWith("you may gain ", StringComparison.Ordinal)
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        if (!new InstructionGame(words.OwnWords!).TargetsPlayer) return;
        for (var i = 0; i < 8; i++)
            game.Script(you).QueueTargets([InstructionGame.Opponent(game, you)]);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var instruction = new InstructionGame(words.OwnWords!);
        var opponent = InstructionGame.Opponent(game, you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Hand.Count, now[seat].Hand.Count);
            Assert.Equal(was[seat].Life + firings * instruction.LifeDelta(you, game.Players[seat], opponent), now[seat].Life);
        }
    }
}
