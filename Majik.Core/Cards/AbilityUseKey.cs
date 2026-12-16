namespace Majik.Core.Cards;

/// <summary>
/// CR 602.5b, 603.2 — which ability of an object a limit on its uses in a turn counts: the line it is printed as,
/// and, for one an effect grants or one with no line, what tells it apart. Other objects are named by
/// <see cref="ObjectRef"/> and ids by <see cref="Guid"/>, never inside the text, so that a copy of the game that
/// names its objects anew can name them here too. Copies can share immutable keys, keeping the
/// dictionary entries the same size even when the key carries several object identities.
/// </summary>
/// <param name="Text">The line, or the place of a granted ability among those of the card it is from.</param>
/// <param name="GrantedBy">The object whose effect grants it.</param>
/// <param name="From">The card it is an ability of.</param>
/// <param name="Ability">The ability itself.</param>
internal sealed record AbilityUseKey(
    string Text, ObjectRef? GrantedBy = null, ObjectRef? From = null, Guid? Ability = null)
{
    public static implicit operator AbilityUseKey(string line) => new(line);
}
