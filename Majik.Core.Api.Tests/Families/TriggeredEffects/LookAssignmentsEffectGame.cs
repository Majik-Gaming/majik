using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LookAssignmentsEffectGame : TriggeredEffectGame
{
    private readonly ConditionalWeakTable<TestGame, LookAssignmentsObserver> _observations = new();

    internal override string Id => LookAssignmentsInstructionGame.Key;
    internal override (string Trigger, string Effect) Example => ("When ~ enters", LookAssignmentsInstructionGame.Example);

    internal override TriggeredWords? Read(string trigger, string effect) => LookAssignmentsObserver.Reads(effect)
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        LookAssignmentsObserver.Stock(game, you, words.OwnWords!);
        var observer = new LookAssignmentsObserver(game, you, words.OwnWords!);
        _observations.AddOrUpdate(game, observer);
        observer.Queue();
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings) => _observations.GetValue(game,
            _ => throw new InvalidOperationException("No arranged library look.")).Check(firings);
}
