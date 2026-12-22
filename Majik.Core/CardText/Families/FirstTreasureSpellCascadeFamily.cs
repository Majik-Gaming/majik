using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The complete line "The first spell you cast each turn that mana from a Treasure was spent to cast has cascade."
/// (CR 604.1, 601.2h-i, 109.5, 702.85a): a static ability of a permanent that gives one instance of cascade to its
/// controller's spell, cast from anywhere, when mana from a Treasure was spent to cast it and they have cast no other
/// such spell this turn. The turn's casts are read, so a spell cast before the permanent arrived counts, as does one
/// that was countered; a copy is not cast. The parameter is the qualification and the keyword. Read only as a paragraph
/// of a permanent of one face that stands under no mode, level or chapter; a line that names another zone, source of
/// mana, keyword or trailing effect is not this family's.
/// </summary>
public sealed class FirstTreasureSpellCascadeFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "first-treasure-spell-cascade";
    public const string TreasureCascade = "treasure-mana-cascade";

    private const string Printed =
        "The first spell you cast each turn that mana from a Treasure was spent to cast has cascade.";
    private static readonly string[] PermanentTypes = ["Artifact", "Creature", "Enchantment", "Land", "Planeswalker", "Battle"];
    private static readonly LineReading Reading = new(FamilyName, TreasureCascade);

    private static readonly StaticSpellKeywordGrantDef Grant = new(
        new CostSpellFilter.Any(), SpellOrigin.Any, GrantedSpellKeyword.Cascade,
        Ordinal: SpellGrantOrdinal.FirstPaidWithTreasureManaEachTurn);

    public FirstTreasureSpellCascadeFamily()
        : base(FamilyName, "CR 601.2i", "CR 604.1", "CR 109.5", "CR 702.85a", "CR 702.85c", "CR 707.10") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349703116",
            Form = ProofForm.Scenarios,
            Exclusions =
            [
                new(Scenario.Replacement,
                    "CR 601.2i, 604.1, 614.1: the grant is read when the spell becomes cast and produces no event of its own for "
                    + "a replacement effect to change; the cascade it gives is the keyword's own, proved by its games"),
            ],
        };

    protected override LineReading? ReadPrintedLine(PrintedLine line, CardEntity card, string text) =>
        text == Printed && line.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card)
        && PermanentTypes.Any(type => LineText.IsA(card, type))
            ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Printed : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == Reading ? Seq.Of<AbilityDef>(Grant) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is StaticSpellKeywordGrantDef def && def == Grant
            ? AbilitySourceCall.Needing(
                "WithAbility(new StaticSpellKeywordGrantDef(new CostSpellFilter.Any(), SpellOrigin.Any, "
                + "GrantedSpellKeyword.Cascade, Ordinal: SpellGrantOrdinal.FirstPaidWithTreasureManaEachTurn))",
                "Majik.Core.Definitions")
            : null;
}
