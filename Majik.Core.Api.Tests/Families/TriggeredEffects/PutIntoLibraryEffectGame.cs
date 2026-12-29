using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The printed trigger's arrangement delegates to the same library observation as the other hosts.</summary>
internal sealed class PutIntoLibraryEffectGame : TriggeredEffectGame
{
    private sealed record Arrangement(Func<Permanent?> Source, Card[] Chosen)
    {
        internal Action<int>? Check { get; set; }
    }

    private readonly ConditionalWeakTable<TestGame, Arrangement> _arrangements = [];

    internal override string Id => "put-into-library";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", PutIntoLibrarySpellGame.Example);

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        const string may = "you may ";
        var optional = effect.StartsWith(may, StringComparison.Ordinal);
        if (LibraryMoveObserver.Read(optional ? effect[may.Length..] : effect) is not { } move
            || move.Subject.EndsWith(" from your graveyard", StringComparison.Ordinal)
                && move.Place.EndsWith(" of your library", StringComparison.Ordinal)) return null;
        return new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = move.Words, Optional = optional };
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var move = LibraryMoveObserver.Read(words.OwnWords!)!;
        move.Stock(game, you);
        if (move.ChoosesEnd)
            for (var i = 0; i < 8; i++) game.Script(you).QueueMode(0);
        var opponent = InstructionGame.Opponent(game, you);
        Card[] chosen = move.HasTarget ? [move.Target(game, you, opponent, 0)] : [];
        for (var i = 0; i < 8; i++)
            foreach (var card in chosen) game.Script(you).QueueTargets([card]);
        _arrangements.AddOrUpdate(game, new(source, chosen));
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        var arrangement = _arrangements.GetValue(game, _ => new(() => null, []));
        var move = LibraryMoveObserver.Read(words.OwnWords!)!;
        var chosen = move.HasTarget ? arrangement.Chosen : arrangement.Source() is
            { Zone: ZoneType.Battlefield or ZoneType.Graveyard, HasLeftTheGame: false } source
            && (source.IsPresentOnBattlefield || !source.IsToken) ? [source] : [];
        arrangement.Check = move.Watch(game, chosen, move.HasTarget ? null : arrangement.Source()?.Owner);
    }

    // The observer checks the exact added card and the rest of the library, including every unrelated permanent.
    internal override bool ChangesUnnamed(Permanent permanent) => permanent.Zone == ZoneType.Library;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var arrangement = _arrangements.GetValue(game, _ => throw new InvalidOperationException("The resolution was not observed."));
        if (firings > 0 && words.OwnWords!.StartsWith("put up to one other target ", StringComparison.Ordinal)
            && arrangement.Source() is { Zone: ZoneType.Graveyard, IsToken: false } departed)
        {
            // The departed card satisfies the graveyard noun. Only "other" makes it ineligible (CR 115.1c, 400.7e).
            var requests = game.Script(you).TargetRequestsSeen;
            Assert.NotEmpty(requests);
            var request = requests[^1];
            Assert.Contains(arrangement.Chosen[0], request.LegalCandidates);
            Assert.DoesNotContain(departed, request.LegalCandidates);
        }
        arrangement.Check!(firings);
    }
}
