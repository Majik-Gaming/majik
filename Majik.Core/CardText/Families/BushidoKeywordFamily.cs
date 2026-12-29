using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A whole line of fixed Bushido instances on a single-face creature (CR 702.45a).
/// Each instance triggers separately (CR 702.45b), so the citation keeps the values in printed order.
/// </summary>
/// <remarks>
/// Reads fixed printed Bushido on one-face creatures and keeps repeated instances in order (#5993). A generated definition
/// writes each instance as <c>WithKeyword(name, value)</c>, for the fixed values the keyword trigger registry supports. Every
/// other line of a card that has this one still needs its own proof.
/// </remarks>
public sealed class BushidoKeywordFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string One = "1";
    public const string GreaterThanOne = ">1";

    public BushidoKeywordFamily() : base("bushido", "CR 702.45a", "CR 702.45b", "CR 207.2") => Info = Info with
    {
        Item = "Majik-Gaming/majik#5993",
        Form = ProofForm.Scenarios,
        Partitions = [One, GreaterThanOne],
    };

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        NumberedCombatKeywordLine.Read(Name, Bushido.Keyword, text, card);

    protected override string? PrintLine(LineReading reading) => NumberedCombatKeywordLine.Print(reading, Bushido.Keyword);

    public override Seq<AbilityDef>? Define(LineReading reading) => NumberedCombatKeywordLine.Define(reading, Name, Bushido.Keyword);

    // A fixed keyword value uses the same builder call for triggered and static abilities.
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is AbilityDef.Keyword { Value: >= 0 and int value } keyword && SupportsFixedKeywordValue(keyword.Name, value)
            ? new AbilitySourceCall($"WithKeyword({DefinitionLiterals.Literal(keyword.Name)}, {DefinitionLiterals.Number(value)})")
            : null;

    private static bool SupportsFixedKeywordValue(string name, int value) =>
        KeywordTriggers.RequiresValue(name) || BloodthirstReplacement.IsKeyword(name)
        || value > 0 && KeywordMarkers.IsNumbered(name);
}
