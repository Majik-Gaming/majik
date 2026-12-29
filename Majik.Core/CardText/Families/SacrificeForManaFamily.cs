using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>One mana ability with a self-sacrifice cost and a fixed output (CR 605.1a, 605.3b, 701.21a).</summary>
public sealed class SacrificeForManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "sacrifice-for-mana";
    private const string Add = ": Add ";

    public SacrificeForManaFamily() : base(FamilyName, "CR 605.1a", "CR 605.3b", "CR 701.21a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360443859" };

    public override bool ClaimsNoCardYet => true;

    protected override IReadOnlyList<string> RequiredWords { get; } = ["Sacrifice ", Add];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
            return null;
        var cut = text.IndexOf(Add, StringComparison.Ordinal);
        if (cut < 0 || !text.EndsWith('.')) return null;
        var grammar = Grammar.Engine.Start(card);
        if (grammar.Read<CostDef>(NodeKind.Cost, new Phrase(text[..cut], card))
            is not CostDef.SacrificeSelf { PrintedReference: { } self }) return null;
        var reading = new LineReading(Name, LineText.Letters(text[(cut + Add.Length)..^1]), self);
        return PrintLine(reading) == text ? reading : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: { Length: > 0 } self, Rest: null }
        && TapForManaFamily.PartitionOf(reading) == TapForManaFamily.FixedMana
            ? Print(self, LineText.Symbols(reading.Parameters)) : null;

    internal static string? Print(TapManaDef mana, string self) =>
        mana is { Tap: false, SacrificeSelf: true, IsPlainMana: true, Outputs: [var output] }
            ? Print(self, output) : null;

    private static string Print(string self, string output) => $"Sacrifice {self}{Add}{output}.";

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && PrintLine(reading) is not null
            ? Seq.Of<AbilityDef>(new TapManaDef(new Seq<string>(TapForManaFamily.OptionsOf(reading.Parameters).Select(LineText.Symbols)),
                SacrificeSelf: true, Tap: false)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is TapManaDef { Tap: false, SacrificeSelf: true, IsPlainMana: true, Outputs: [var output] }
            ? new AbilitySourceCall($"WithAbility(new TapManaDef(Seq.Of({DefinitionLiterals.Literal(output)}), SacrificeSelf: true, Tap: false))")
            : null;
}
