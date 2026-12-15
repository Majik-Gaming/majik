using Majik.Core.Cards;

namespace Majik.Core.Simulation;

/// <summary>
/// Which object of a game each object of a seat's copy stands for: how a choice made in the copy is applied to
/// the game it was made for (a card by <see cref="LiveOf(ICard)"/>, a spell or an ability on the stack, an
/// ability or a target by the id it has). Held by whoever asked for the copy and by nothing in it: the copy's
/// own ids say nothing about the game (CR 400.2, 708.5), and a search that plays on the copy has no way here.
/// </summary>
public sealed class SeatForkHandles
{
    private readonly Dictionary<ICard, ICard> _live = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ICard, ICard> _copy = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Guid, Guid> _liveIds = [];
    private readonly Dictionary<Guid, Guid> _copyIds = [];

    internal SeatForkHandles() { }

    internal void Add(ICard live, ICard copy)
    {
        _live[copy] = live;
        _copy[live] = copy;
    }

    internal void Add(Guid live, Guid copy)
    {
        _liveIds[copy] = live;
        _copyIds[live] = copy;
    }

    /// <summary>The game's card that <paramref name="copied"/> stands for; null for a card of no zone there.</summary>
    public ICard? LiveOf(ICard copied) => _live.GetValueOrDefault(copied);

    /// <summary>The copy's card for <paramref name="live"/>; null for a card in no zone of the game.</summary>
    public ICard? CopyOf(ICard live) => _copy.GetValueOrDefault(live);

    /// <summary>The game's id of the ability, stack object or target the copy knows as <paramref name="copied"/>.</summary>
    public Guid? LiveIdOf(Guid copied) => _liveIds.TryGetValue(copied, out var id) ? id : null;

    /// <summary>The copy's id of the ability, stack object or target the game knows as <paramref name="live"/>.</summary>
    public Guid? CopyIdOf(Guid live) => _copyIds.TryGetValue(live, out var id) ? id : null;
}
