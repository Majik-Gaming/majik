using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class InstructionLifeResultEffectGame : TriggeredEffectGame
{
    private sealed class Witness(Player you)
    {
        internal Player You { get; } = you;
        internal Action<int>? Check { get; set; }
    }

    private readonly ConditionalWeakTable<TestGame, Witness> _witnesses = new();

    internal override string Id => "life-from-instruction";
    internal override (string Trigger, string Effect) Example =>
        ("At the beginning of your upkeep", InstructionLifeResultGame.Fixed(1));

    internal override TriggeredWords? Read(string trigger, string effect) =>
        InstructionLifeResultGame.Reads(effect)
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        _witnesses.AddOrUpdate(game, new Witness(you));
        InstructionLifeResultGame.Arrange(game, you, words.OwnWords!);
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        Assert.True(_witnesses.TryGetValue(game, out var witness));
        witness!.Check = InstructionLifeResultGame.Watch(game, witness.You, words.OwnWords!);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        Assert.True(_witnesses.TryGetValue(game, out var witness));
        Assert.NotNull(witness!.Check);
        witness.Check(firings);
        for (var seat = 0; seat < game.Players.Count; seat++)
        {
            Assert.Equal(was[seat].Hand.Count, now[seat].Hand.Count);
            Assert.Equal(was[seat].Library, now[seat].Library);
        }
    }
}
