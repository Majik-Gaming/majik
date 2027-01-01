namespace Majik.Core.CardText;

/// <summary>
/// What a whole-line family (line-shape proof design 4.5) reads a printed line into: the family and the parameters
/// a done record cites it by (<c>family:name(parameters)</c>), and the one word of the line that the parameters
/// leave out, when the line has one (<see cref="Self"/>).
/// </summary>
/// <param name="Family">The family's name in a citation.</param>
/// <param name="Parameters">The parameters of the citation. They contain no comma (a record's proofs are separated by one).</param>
/// <param name="Self">What the line calls the card itself when that is not in the parameters: "land" or "artifact" for
/// "This land deals 1 damage to you." (CR 109.2), "~" when the line names the card. Not part of a citation: a card's
/// own kind and name come from the card.</param>
/// <param name="Rest">The words of the line a citation leaves out because a per-card game plays them (the effect of a printed
/// zone ability, its label and its "activate only" clauses); null for a family whose citation carries every word. The render
/// writes them back.</param>
public sealed record LineReading(string Family, string Parameters, string? Self = null, string? Rest = null)
{
    // The name a name qualifier of the line takes from the card it stands on, kept only when that card is outside the embedded
    // pool (CR 201.2a): the line read again on its own cannot look it up. It is independent of how the line calls its source (Self).
    internal string? NamedSource { get => _origin.Name; init => _origin = new(value); }

    /// <summary>The least card that answers to <see cref="NamedSource"/>, for a reader that asks a card for its name.</summary>
    internal CardData.CardEntity? NamedCard => NamedSource is { } name ? new() { Name = name } : null;

    private readonly Origin _origin;

    // A face in a fused pair gets a face-qualified citation. Other readings retain their established citations.
    internal bool FuseFace { get; init; }

    // Where a line was found says nothing about what it says: the same words read on two cards, or cited and read again, are
    // one reading. Only this member is left out; the record compares every other one.
    private readonly struct Origin(string? name) : IEquatable<Origin>
    {
        internal string? Name { get; } = name;

        public bool Equals(Origin other) => true;

        public override bool Equals(object? obj) => obj is Origin;

        public override int GetHashCode() => 0;
    }
}
