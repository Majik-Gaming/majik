using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Rules;

/// <summary>CR 401.5. A newly uncovered top cannot be seen through a standing effect while a spell or
/// ability is being proposed. Each proposal remembers what was on top of all the libraries when it began.</summary>
internal sealed class LibraryTopProposalVisibility(IReadOnlyList<Player> players)
{
    private readonly List<Observation> _observations = [];
    private int _depth;
    private long _nextId;

    internal bool IsActive => _depth > 0;

    internal Scope Begin()
    {
        if (_depth == _observations.Count) _observations.Add(new(players.Count));
        var observation = _observations[_depth++];
        observation.Id = ++_nextId;
        for (var i = 0; i < players.Count; i++)
        {
            var cards = players[i].Zones.Library.CardsView;
            observation.Tops[i] = cards.Count > 0 ? Identity(cards[0]) : null;
        }
        return new(this, observation.Id);
    }

    internal bool Allows(Player owner, ICard card)
    {
        if (_depth == 0) return true;
        for (var i = 0; i < players.Count; i++)
        {
            if (!ReferenceEquals(players[i], owner)) continue;
            var current = Identity(card);
            for (var depth = 0; depth < _depth; depth++)
                if (_observations[depth].Tops[i] != current) return false;
            return true;
        }
        return false;
    }

    private static ObjectRef Identity(ICard card) => card is Card concrete ? concrete.Ref : new(card.InstanceId, 0);

    private sealed class Observation(int seats)
    {
        public long Id { get; set; }
        public ObjectRef?[] Tops { get; } = new ObjectRef?[seats];
    }

    internal readonly struct Scope(LibraryTopProposalVisibility owner, long id) : IDisposable
    {
        public void Dispose()
        {
            // Commit can end the scope before the proposal's finally runs. A later or nested proposal owns its own id.
            if (owner is { _depth: > 0 } && owner._observations[owner._depth - 1].Id == id) owner._depth--;
        }
    }
}
