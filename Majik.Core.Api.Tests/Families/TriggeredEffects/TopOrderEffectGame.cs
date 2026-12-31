using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TopOrderEffectGame : TriggeredEffectGame
{
    private readonly PerGame<Action<int>> _checks = new();
    internal override string Id => "reorder-library-top";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", TopOrderInstructionGame.Example);
    internal override TriggeredWords? Read(string trigger, string effect) => TopOrderObserver.Reads(effect)
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect, Optional = effect.StartsWith("you may ", StringComparison.Ordinal) }
        : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var look = new TopOrderObserver(game, you, words.OwnWords!);
        look.Stock();
        if (TopOrderObserver.TargetsPlayer(words.OwnWords!))
            for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([look.Owner]);
        look.Queue(8);
        _checks[game] = look.Watch();
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings) => _checks[game](firings);
}
