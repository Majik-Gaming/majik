using System.Runtime.CompilerServices;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PutIntoLibraryInstructionGame : TriggerInstructionGame
{
    private readonly ConditionalWeakTable<TestGame, Card[]> _targets = [];

    internal override string Id => PutIntoLibraryRow.Partition;
    internal override IReadOnlyList<string> Words =>
        [PutIntoLibrarySpellGame.Example, "put target card from a graveyard on the bottom of its owner's library",
            "put this creature on top of its owner's library"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        !words.Contains("target ", StringComparison.Ordinal) && at is not SelfDeathEventGame ? at.CannotChangeSource : null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var move = LibraryMoveObserver.Read(words)!;
        move.Stock(game, you);
        if (!move.HasTarget) return;

        if (!move.Subject.EndsWith(" graveyard", StringComparison.Ordinal))
        {
            _targets.AddOrUpdate(game, DestroyTargetInstructionGame.Victims(game, you, head, words));
            return;
        }

        var targets = Enumerable.Range(0, 8).Select(index => move.Target(game, you, Opponents(game, you)[0], index)).ToArray();
        _targets.AddOrUpdate(game, targets);
        foreach (var card in targets) game.Script(you).QueueTargets([card]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var move = LibraryMoveObserver.Read(words)!;
        if (move.HasTarget) return move.Watch(game, _targets.GetValue(game, _ =>
            throw new InvalidOperationException("No library targets were arranged.")));
        // CR 400.7, 701.24c: the source can already be gone while its owner's library is still shuffled.
        var available = source.IsPresentOnBattlefield || source.Zone == ZoneType.Graveyard;
        return move.Watch(game, available ? [source] : [], source.Owner);
    }
}
