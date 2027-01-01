using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 615.12. Read the scope of a permanent's standing damage-prevention prohibition.</summary>
public sealed class DamageSuppressionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "damage-suppression";

    public DamageSuppressionFamily() : base(FamilyName, "CR 611.3", "CR 615.12") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348938695" };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["can't be prevented."];

    private static string? TextOf(UnpreventableDamage damage) => damage switch
    {
        UnpreventableDamage.All => "Damage can't be prevented.",
        UnpreventableDamage.Combat => "Combat damage can't be prevented.",
        UnpreventableDamage.Source => "Damage that would be dealt by this creature can't be prevented.",
        UnpreventableDamage.ControlledCreatureCombat => "Combat damage that would be dealt by creatures you control can't be prevented.",
        _ => null,
    };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        foreach (var scope in Enum.GetValues<UnpreventableDamage>())
            if (text == TextOf(scope)) return new(Name, scope.ToString());
        return null;
    }

    protected override string? PrintLine(LineReading reading) =>
        Enum.TryParse<UnpreventableDamage>(reading.Parameters, out var scope) ? TextOf(scope) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is not null && Enum.TryParse<UnpreventableDamage>(reading.Parameters, out var scope)
            ? Seq.Of<AbilityDef>(new DamageSuppressionDef(scope)) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is DamageSuppressionDef frame ? TextOf(frame.Damage) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is DamageSuppressionDef frame && TextOf(frame.Damage) is not null
            ? new($"WithAbility({frame.SourceIn(new DefinitionSourceWriter(cardName))})") : null;
}
