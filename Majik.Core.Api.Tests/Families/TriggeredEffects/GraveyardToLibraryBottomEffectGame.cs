using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class GraveyardToLibraryBottomEffectGame : TriggeredEffectGame
{
    private readonly GraveyardToLibraryBottomInstructionGame _game = new();

    internal override string Id => _game.Id;
    internal override (string Trigger, string Effect) Example => ("When ~ enters", _game.Words[0]);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        _game.Words.Contains(effect) ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        _game.ArrangeGraveyards(game, you);

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        _game.WatchGraveyards(game)(firings);
    }
}
