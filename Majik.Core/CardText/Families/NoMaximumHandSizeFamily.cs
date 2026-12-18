using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A printed line that is wholly "You have no maximum hand size." (CR 402.2): a static ability of the permanent, in
/// force while it is on the battlefield, for its controller. The parameter is the scope, "you". Read only as a paragraph
/// of a permanent of one face that stands under no mode, level or chapter; a grant ("Enchanted creature has ..."), a
/// compound line, a condition, "Players have no maximum hand size." and the one-shot "for the rest of the game" are
/// not this family's.
/// </summary>
public sealed class NoMaximumHandSizeFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "no-maximum-hand-size";
    public const string You = "you";

    private const string Line = "You have no maximum hand size.";

    private static readonly string[] PermanentTypes = ["Artifact", "Creature", "Enchantment", "Land", "Planeswalker", "Battle"];

    public NoMaximumHandSizeFamily() : base(FamilyName, "CR 402.2", "CR 514.1") => Info = Info with
    {
        Item = "Majik-Gaming/majik#6521",
        Form = ProofForm.Scenarios,
        Partitions = [You],
        Exclusions =
        [
            new ScenarioExclusion(Scenario.LastKnownInformation,
                "CR 402.2, 514.1: the rule is read when the cleanup step discards, from the permanents then on the "
                + "battlefield, so nothing resolves later that could read a source that left or changed"),
            new ScenarioExclusion(Scenario.Replacement,
                "CR 402.2, 604.1, 614.1: a replacement effect watches for an event, and this static ability makes none: it "
                + "is simply true, and while it is, the cleanup step has no discard to replace"),
        ],
    };

    public static string PartitionOf(LineReading reading) => reading.Parameters;

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text == Line && card is not null && LineText.HasOneFace(card) && PermanentTypes.Any(type => LineText.IsA(card, type))
        && LineText.UnconditionalParagraph(card, text) is not null
            ? new LineReading(Name, You)
            : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: You, Self: null, Rest: null } ? Line : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is null ? null : Seq.Of<AbilityDef>(new NoMaximumHandSizeDef());

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is NoMaximumHandSizeDef ? new AbilitySourceCall("WithAbility(new NoMaximumHandSizeDef())") : null;
}
