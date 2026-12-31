using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Events;

/// <summary>
/// CR 701 — a keyword action was performed: published once by the one entry
/// point of each action in <see cref="Majik.Core.Keywords.KeywordActionFamilies"/>,
/// after the action is complete (CR 701.22d, 701.25d: also when part of it
/// was impossible, as with an empty library). An action of amount 0 is no
/// event (CR 701.22b, 701.25c).
/// <para>
/// This is what "whenever you scry / fight / proliferate" reads, and what the
/// family proofs read to tell that a card's line ran the family's action with
/// its printed parameters (#4888).
/// </para>
/// </summary>
public sealed class KeywordActionEvent : GameEvent
{
    /// <summary>The action's family name (<see cref="Majik.Core.Keywords.KeywordActionFamilies"/>).</summary>
    public string Action { get; }

    /// <summary>The player who performed the action: the player who scried,
    /// surveilled, milled, investigated or proliferated; for a fight, the
    /// controller of the first creature.</summary>
    public Player Player { get; }

    /// <summary>The N the instruction gave ("scry 2", "mills three cards"),
    /// also when fewer cards were there; 1 for an action with no number.</summary>
    public int Amount { get; }

    /// <summary>The objects acted on: the cards looked at or milled, the two
    /// creatures that fought, the tokens created by investigating, the permanents chosen.</summary>
    public IReadOnlyList<ICard> Objects { get; }

    /// <summary>CR 400.7, 701.44c, 701.50b. The object that explored, connived or adapted, even
    /// when the card in <see cref="Objects"/> already represents a later object.</summary>
    public ObjectRef? Subject => (Objects as PermanentSubject)?.Reference;

    internal KeywordActionEvent(string action, Player player, int amount, Card card, ObjectRef subject)
        : this(action, player, amount, new PermanentSubject(card, subject)) { }

    // Carry the reference in place of the singleton list. Other actions keep their existing storage.
    private sealed class PermanentSubject(Card card, ObjectRef reference) : IReadOnlyList<ICard>
    {
        internal ObjectRef Reference { get; } = reference;
        public int Count => 1;
        public ICard this[int index] => index == 0 ? card : throw new ArgumentOutOfRangeException(nameof(index));
        public IEnumerator<ICard> GetEnumerator() { yield return card; }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public KeywordActionEvent(string action, Player player, int amount, IReadOnlyList<ICard> objects)
    {
        Action = action ?? throw new ArgumentNullException(nameof(action));
        Player = player ?? throw new ArgumentNullException(nameof(player));
        Amount = amount;
        Objects = objects ?? throw new ArgumentNullException(nameof(objects));
    }
}
