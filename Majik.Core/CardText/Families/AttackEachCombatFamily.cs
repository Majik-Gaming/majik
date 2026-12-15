using Majik.Core.CardData;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>The recurring attack requirement printed on a single-face creature (CR 604.1, 611.3b, 508.1d).</summary>
public sealed class AttackEachCombatFamily : WholeLineFamily
{
    public const string FamilyName = "attack-each-combat";
    internal const string Sentence = "This creature attacks each combat if able.";

    public AttackEachCombatFamily() : base(FamilyName, "CR 508.1d", "CR 506.4", "CR 604.1", "CR 611.3b", "CR 207.2")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = "Majik-Gaming/majik#5927",
            Exclusions = [new(Scenario.Replacement, "CR 508.1d, 614.1: checking a declaration is a rules check with no event to replace")],
        };
    }

    internal static bool Matches(CardEntity? card, string text) =>
        card is not null && (text.AsSpan().Trim().SequenceEqual(Sentence) || (text.Contains('(') && LineText.Bare(text) == Sentence))
        && LineText.HasOneFace(card) && LineText.IsA(card, "Creature");

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        Matches(card, text) ? new LineReading(Name, "this") : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: "this", Self: null, Rest: null } ? Sentence : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => TryRender(reading) is null
        ? null
        : Seq.Of<AbilityDef>(new AbilityDef.Keyword(CombatAbilities.AttacksEachCombat));
}
