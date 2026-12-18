using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "{T}: Add one mana of any color (or type) that a land … could produce." (CR 605.1a, 106.7): a land an opponent
/// controls, a land you control, or a basic land you control.
/// </summary>
/// <remarks>
/// The parameters are <c>scope;colors</c> or <c>scope;types</c>, the scope "opponent", "you" or "basic". A color is one
/// of five; a type is a color or colorless (CR 106.1b). The set is read from the game each time the ability is used, for
/// whoever controls the permanent then, and an empty one leaves an ability that taps the permanent for no mana
/// (CR 106.5, 605.2). A line that reads the Gates you control, asks a price beside {T}, or adds more than one mana is
/// not this family's. A card's other lines have their own proofs.
/// </remarks>
public sealed class CouldProduceManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "could-produce-mana";
    public const string AnOpponentsLand = "an opponent's land";
    public const string YourLand = "your land";
    public const string YourBasicLand = "your basic land";

    private const string Colors = "colors";
    private const string Types = "types";

    // Each scope with its word in the parameters, its words on the card and its partition.
    private static readonly (ReflectedLands Lands, string Parameter, string Printed, string Partition)[] Scopes =
    [
        (ReflectedLands.OpponentControls, "opponent", "land an opponent controls", AnOpponentsLand),
        (ReflectedLands.YouControl, "you", "land you control", YourLand),
        (ReflectedLands.BasicYouControl, "basic", "basic land you control", YourBasicLand),
    ];

    private static readonly Regex Shape = new(
        @"^\{T\}: Add one mana of any (?<kind>color|type) that a (?<lands>"
        + string.Join("|", Scopes.Select(s => s.Printed)) + @") could produce\.\z",
        RegexOptions.CultureInvariant);

    public CouldProduceManaFamily() : base(FamilyName, "CR 605.1a", "CR 106.7") => Info = Info with
    {
        Item = "Majik-Gaming/majik#6520",
        Form = ProofForm.Scenarios,
        Partitions = [AnOpponentsLand, YourLand, YourBasicLand],
        Wordings = ["an opponent"],
        Exclusions =
        [
            new ScenarioExclusion(Scenario.LastKnownInformation,
                "CR 605.3b: a mana ability resolves immediately after it is activated, so its source cannot leave or change before it resolves"),
        ],
    };

    public static string PartitionOf(LineReading reading) =>
        Scopes.Single(s => reading.Parameters.StartsWith(s.Parameter + ";", StringComparison.Ordinal)).Partition;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (Shape.Match(text) is not { Success: true } m) return null;
        var scope = Scopes.Single(s => s.Printed == m.Groups["lands"].Value);
        return new LineReading(Name, $"{scope.Parameter};{(m.Groups["kind"].Value == "color" ? Colors : Types)}");
    }

    protected override string? PrintLine(LineReading reading) => SetOf(reading.Parameters) is { } set
        ? $"{{T}}: Add one mana of any {(set.ColorsOnly ? "color" : "type")} that a "
            + $"{Scopes.Single(s => s.Lands == set.Lands).Printed} could produce."
        : null;

    /// <summary>One <see cref="TapManaDef"/> with no printed output: its set is what the lines' lands could produce.</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null && SetOf(reading.Parameters) is { } set
            ? Seq.Of<AbilityDef>(new TapManaDef(default, Set: set))
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TapManaDef { Set: ManaOutputSet.CouldProduce set } tap
            || Scopes.All(s => s.Lands != set.Lands) || tap != new TapManaDef(default, Set: set))
            return null;

        return new AbilitySourceCall("WithAbility(new TapManaDef(default, Set: new ManaOutputSet.CouldProduce("
            + $"ReflectedLands.{set.Lands}, ColorsOnly: {(set.ColorsOnly ? "true" : "false")})))");
    }

    private static ManaOutputSet.CouldProduce? SetOf(string parameters)
    {
        if (parameters.Split(';') is not [var scope, var kind] || kind is not (Colors or Types)) return null;
        var found = Array.FindIndex(Scopes, s => s.Parameter == scope);
        return found < 0 ? null : new ManaOutputSet.CouldProduce(Scopes[found].Lands, kind == Colors);
    }
}
