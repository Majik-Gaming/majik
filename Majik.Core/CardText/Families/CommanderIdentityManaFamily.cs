using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "{T}: Add one mana of any color in your commander's color identity." (CR 605.1a, 903.4, 106.5): the whole line,
/// with no price, no rider and no other ability around it.
/// </summary>
/// <remarks>
/// The one reading has the parameter <see cref="Identity"/>. The set is read from the game each time the ability is
/// used, for whoever controls the permanent then: the colors of the combined color identity of the commanders that
/// player began the game with (CR 903.4, 702.124c), as fixed when the game began (CR 903.4a). A player with no
/// commander, or whose commanders have no color, has an empty set: the ability can still be activated, the permanent
/// taps and no mana is added (CR 106.5, 605.2, 903.4f). A line with another cost ("{1}, {T}: …"), a rider ("When that
/// mana is spent …") or a sentence after it is not this family's, and neither is "any color" or "any color that a land
/// could produce". The card's other lines have their own proofs.
/// </remarks>
public sealed class CommanderIdentityManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "commander-identity-mana";

    /// <summary>The parameter of the one reading.</summary>
    public const string Identity = "identity";

    private const string Printed = "{T}: Add one mana of any color in your commander's color identity.";

    public CommanderIdentityManaFamily() : base(FamilyName, "CR 605.1a", "CR 903.4", "CR 106.5") => Info = Info with
    {
        Item = "Majik-Gaming/majik#5003",
        Form = ProofForm.Scenarios,
        Exclusions =
        [
            new ScenarioExclusion(Scenario.LastKnownInformation,
                "CR 605.3b: a mana ability resolves immediately after it is activated, so its source cannot leave or change before it resolves"),
        ],
    };

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        string.Equals(text, Printed, StringComparison.Ordinal) ? new LineReading(Name, Identity) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading.Parameters == Identity ? Printed : null;

    /// <summary>One <see cref="TapManaDef"/> with no printed output: its set is the commander's color identity.</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null && reading.Parameters == Identity
            ? Seq.Of<AbilityDef>(Frame)
            : null;

    private static TapManaDef Frame => new(default, Set: new ManaOutputSet.CommanderIdentity());

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is TapManaDef tap && tap == Frame
            ? new AbilitySourceCall("WithAbility(new TapManaDef(default, Set: new ManaOutputSet.CommanderIdentity()))")
            : null;
}
