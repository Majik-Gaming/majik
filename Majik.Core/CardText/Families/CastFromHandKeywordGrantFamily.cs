using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The complete line "Enchantment spells you cast from your hand have cascade." (CR 604.1, 601.2i, 702.85a, 702.85b):
/// a static ability of a permanent that gives one instance of cascade to each enchantment spell its controller casts
/// from their hand, as the spell becomes cast and after its costs are paid. It is not a grant to the card: a copy of the
/// spell, a spell cast from anywhere but the caster's hand (the cascade's own cast from exile, a flashback, the command
/// zone), and a spell its controller's opponents cast are not given it. The parameter is the spells and the keyword.
/// Read only as a paragraph of a permanent of one face that stands under no mode, level or chapter; "Commander spells
/// you cast have cascade.", the same line for instants and sorceries, and a line with a condition are not this family's.
/// </summary>
public sealed class CastFromHandKeywordGrantFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "cast-from-hand-keyword-grant";
    public const string EnchantmentCascade = "enchantment-cascade";

    private const string Printed = "Enchantment spells you cast from your hand have cascade.";
    private static readonly string[] PermanentTypes = ["Artifact", "Creature", "Enchantment", "Land", "Planeswalker", "Battle"];
    private static readonly LineReading Reading = new(FamilyName, EnchantmentCascade);

    private static readonly StaticSpellKeywordGrantDef Grant = new(
        new CostSpellFilter.Type(CardType.Enchantment), SpellOrigin.Hand, GrantedSpellKeyword.Cascade);

    public CastFromHandKeywordGrantFamily()
        : base(FamilyName, "CR 601.2i", "CR 604.1", "CR 109.5", "CR 702.85a", "CR 702.85b", "CR 707.10") =>
        Info = Info with
        {
            Item = "Majik-Gaming/majik.project#349503720",
            Form = ProofForm.Scenarios,
            Partitions = [EnchantmentCascade],
            Exclusions =
            [
                new(Scenario.Replacement,
                    "CR 601.2i, 604.1, 614.1: the grant is read when the spell becomes cast and produces no event of its own for "
                    + "a replacement effect to change; the cascade it gives is the keyword's own, proved by its games"),
            ],
        };

    public static string PartitionOf(LineReading reading) => reading.Parameters;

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
                "WithAbility(new StaticSpellKeywordGrantDef(new CostSpellFilter.Type(CardType.Enchantment), SpellOrigin.Hand, "
                + "GrantedSpellKeyword.Cascade))",
                "Majik.Core.Cards.Types")
            : null;
}
