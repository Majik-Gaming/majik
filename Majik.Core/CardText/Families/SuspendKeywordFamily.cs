using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 702.62a: a whole printed suspend line with a fixed count and mana cost.</summary>
public sealed class SuspendKeywordFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "suspend-keyword";

    public SuspendKeywordFamily() : base(FamilyName, "CR 116.2f", "CR 702.62a", "CR 702.62b") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348708985",
            Form = ProofForm.Scenarios,
        };

    protected override IReadOnlyList<string> RequiredWords { get; } = [SuspendOracleParser.Prefix];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        var bare = LineText.Bare(text);
        if (!bare.StartsWith(SuspendOracleParser.Prefix, StringComparison.Ordinal)) return null;
        var parameters = bare[SuspendOracleParser.Prefix.Length..];
        return SuspendOracleParser.ReadParameters(parameters) is null ? null : new LineReading(Name, parameters);
    }

    protected override string? PrintLine(LineReading reading) =>
        reading.Self is null && reading.Rest is null && SuspendOracleParser.ReadParameters(reading.Parameters) is { } cost
            ? SuspendOracleParser.Prefix + SuspendOracleParser.Parameters(cost.Count, cost.Mana)
            : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null && SuspendOracleParser.ReadParameters(reading.Parameters) is { } cost
            ? Seq.Of<AbilityDef>(new SuspendDef(cost.Count, cost.Mana))
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is SuspendDef suspend
            ? AbilitySourceCall.Needing($"WithAbility(new SuspendDef({suspend.TimeCounters}, {DefinitionLiterals.Literal(suspend.Mana)}))")
            : null;
}
