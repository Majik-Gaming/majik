using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ProducedManaStaysEffectGame : TriggeredEffectGame
{
    private static readonly ConditionalWeakTable<TestGame, Dictionary<Player, ManaUnit[]>> Seen = [];
    private static readonly ProducedManaStaysInstructionGame Instruction = new();

    internal override string Id => Instruction.Id;
    internal override (string Trigger, string Effect) Example => ("Whenever ~ attacks", ProducedManaStaysInstructionGame.Chosen);

    internal override TriggeredWords? Read(string trigger, string effect) => Instruction.Words.Contains(effect)
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
        : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        ProducedManaStaysInstructionGame.ArrangeChoice(game, you, words.OwnWords!);

    internal override void Observe(TestGame game) => Seen.AddOrUpdate(game,
        game.Players.ToDictionary(seat => seat, seat => seat.ManaPool.Units.Where(unit => unit.Lasts == ManaDuration.Turn).ToArray()));

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var seen = Seen.GetOrCreateValue(game);
        foreach (var seat in game.Players)
            ProducedManaStaysInstructionGame.CheckAdded(seen[seat], words.OwnWords!, seat == you ? firings : 0);
    }
}
