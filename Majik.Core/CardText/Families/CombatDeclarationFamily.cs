using Majik.Core.CardData;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// An intrinsic sentence about how a single-face creature must be declared in combat (CR 508.1, 509.1, 604.1).
/// It reads "All creatures able to block this creature do so.", with the card's own name or "this creature"
/// (CR 201.5): a requirement on each creature that could block it (CR 509.1c), stated by one marker ability for
/// each printed instance. It refuses a filter ("All Walls able to block"), another subject ("enchanted creature",
/// "target creature"), a duration ("this turn"), a condition or an ability word, a sentence that goes on, a quoted
/// ability, and a face of a card with several.
/// </summary>
public sealed class CombatDeclarationFamily : WholeLineFamily
{
    public const string FamilyName = "combat-declaration";

    private const string AllAble = "all-able";
    private const string Prefix = "All creatures able to block ";
    private const string Suffix = " do so.";

    public CombatDeclarationFamily() : base(FamilyName, "CR 509.1a–c", "CR 604.1", "CR 611.3", "CR 613.1f", "CR 707.2", "CR 201.5")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = "Majik-Gaming/majik#6261",
            Exclusions = [new(Scenario.Replacement, "CR 509.1c, 614.1: judging a declaration is a rules check with no event to replace")],
        };
    }

    internal static bool CanRead(CardEntity card) =>
        LineText.HasOneFace(card) && card.Faces.Count == 0 && LineText.IsA(card, "Creature");

    // The word the line names its own card with, or null when the line is not the sentence about this card.
    private static string? SelfWord(string bare, CardEntity card) =>
        bare.StartsWith(Prefix, StringComparison.Ordinal) && bare.EndsWith(Suffix, StringComparison.Ordinal)
        && bare.Length > Prefix.Length + Suffix.Length
        && bare != Prefix + OwnName + Suffix
        && Normalised(bare, card) == Prefix + OwnName + Suffix
            ? bare[Prefix.Length..^Suffix.Length]
            : null;

    /// <summary>The instances of the requirement the card prints: one for each line that is the sentence (CR 702.1).</summary>
    internal static int PrintedInstances(CardEntity card) =>
        card.OracleText?.Contains(Prefix, StringComparison.Ordinal) != true || !CanRead(card)
            ? 0
            : PrintedLines.Of(card).Count(line => BlockingRestrictionFamily.IsUnsectioned(line)
                && SelfWord(line.Text, card) is not null);

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.Contains(Prefix, StringComparison.Ordinal) || !CanRead(card)) return null;
        var bare = LineText.Bare(text);
        if (SelfWord(bare, card) is not { } self) return null;
        return PrintedLines.Of(card).Where(line => line.Text == bare).All(BlockingRestrictionFamily.IsUnsectioned)
            ? new(Name, AllAble, Self: self)
            : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: AllAble, Self.Length: > 0, Rest: null } && reading.Self != OwnName
            ? Prefix + reading.Self + Suffix
            : null;

    protected override string SelfOf(CardEntity? card) => "this creature";

    public override LineReading? Uncite(string citation, CardEntity? card = null)
    {
        var reading = base.Uncite(citation, card);
        if (reading is null || card is null) return reading;
        return PrintedLines.Of(card).Where(BlockingRestrictionFamily.IsUnsectioned).Select(line => Read(card, line.RecordText))
            .FirstOrDefault(found => found?.Parameters == reading.Parameters);
    }

    public override Seq<AbilityDef>? Define(LineReading reading) => reading.Family != Name || TryRender(reading) is null
        ? null
        : Seq.Of<AbilityDef>(new AbilityDef.Keyword(CombatAbilities.AllAbleBlockers));
}
