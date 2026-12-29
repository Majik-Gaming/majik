using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>One mana ability that sacrifices its source and has no mana price (CR 605.1a, 605.3b, 701.21a).</summary>
public sealed class SacrificeForManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "sacrifice-for-mana";

    public SacrificeForManaFamily() : base(FamilyName, "CR 605.1a", "CR 605.3b", "CR 701.21a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360443859" };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["Sacrifice ", FixedManaActivation.Add];

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        FixedManaActivation.Read(text, card) is { Price: null, Sacrifice: { } self } activation
            ? new LineReading(Name, activation.Output + (activation.Tap ? ";tap" : "") + (activation.Once ? ";once" : ""), self)
            : null;

    internal static FixedManaActivation? ActivationOf(LineReading reading)
    {
        if (reading is not { Self: { Length: > 0 } self, Rest: null }) return null;
        return reading.Parameters.Split(';') switch
        {
            [var output] => new FixedManaActivation(output, null, false, self, false),
            [var output, "tap"] => new FixedManaActivation(output, null, true, self, false),
            [var output, "once"] => new FixedManaActivation(output, null, false, self, true),
            [var output, "tap", "once"] => new FixedManaActivation(output, null, true, self, true),
            _ => null,
        };
    }

    protected override string? PrintLine(LineReading reading) => ActivationOf(reading)?.Print();

    internal static string? Print(TapManaDef mana, string self) =>
        mana is { Tap: false, SacrificeSelf: true, IsPlainMana: true, Outputs: [var output] }
            ? $"Sacrifice {self}{FixedManaActivation.Add}{output}." : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null && ActivationOf(reading) is { } activation
            ? Seq.Of<AbilityDef>(activation.Define()) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is TapManaDef { Price: null, SacrificeSelf: true } mana && FixedManaActivation.CanWrite(mana)
            ? new AbilitySourceCall(FixedManaActivation.Write(mana)) : null;
}
