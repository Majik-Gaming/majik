namespace Majik.Core.Cards;

/// <summary>
/// CR 602.5b, 603.2 — which ability of an object a limit on its uses in a turn counts: the line it is printed as,
/// and, for one an effect grants or one with no line, what tells it apart. Names other objects by
/// <see cref="ObjectRef"/> rather than inside the text, so a copy of the game that names its objects anew
/// (<see cref="Simulation.SeatCanonicalForm"/>) names them here too.
/// </summary>
/// <param name="Text">The line, or the place of a granted ability among those of the card it is from.</param>
/// <param name="GrantedBy">The object whose effect grants it.</param>
/// <param name="From">The card it is an ability of.</param>
/// <param name="Ability">The ability itself.</param>
internal readonly record struct AbilityUseKey(
    string Text, ObjectRef? GrantedBy = null, ObjectRef? From = null, Guid? Ability = null)
{
    public static implicit operator AbilityUseKey(string line) => new(line);
}
