using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "{T}: Add one mana of any color in your commander's color identity. When that mana is spent to cast a creature spell
/// that shares a creature type with your commander, scry N." (CR 605.1a, 903.4, 106.6a, 603.7a, 701.22): the whole line,
/// with no price and no other ability around it.
/// </summary>
/// <remarks>
/// The one reading has the parameter <see cref="Count"/>, the number of cards scried. The mana is that of
/// <see cref="CommanderIdentityManaFamily"/>, read from the game each time the ability is used; each unit of it carries
/// the rider (<see cref="ManaRiderDef.ScryWhenCreatureSharesType"/>). The rider is a delayed triggered ability of the
/// spell the mana pays for, controlled by the player who spent it and with the object that made the mana as its source
/// (CR 603.7a, 113.7a), triggered once for each such mana spent, once the spell is cast. It does not happen for a spell
/// whose cast is reversed, a spell that is not a creature spell, one that shares no creature type with a commander of the
/// player who casts it (either of two partners, CR 702.124e), or mana spent on an ability (CR 106.6). A line with another
/// cost, another effect after the rider or another scope of spell is not this family's. This is not the plain identity
/// family's: unlike it, this line has a last-known-information cell, because the permanent can leave before its mana is
/// spent. The card's other lines have their own proofs.
/// </remarks>
public sealed partial class CommanderIdentityScryManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "commander-identity-scry-mana";

    /// <summary>The parameter of the reading: how many cards are scried, in digits.</summary>
    public const string Count = "count";

    private const string Head = "{T}: Add one mana of any color in your commander's color identity. When that mana is spent to cast a creature spell that shares a creature type with your commander, scry ";

    public CommanderIdentityScryManaFamily() : base(FamilyName, "CR 605.1a", "CR 106.6a", "CR 603.7a", "CR 903.4") => Info = Info with
    {
        Item = "Majik-Gaming/majik#5003",
        Form = ProofForm.Scenarios,
    };

    [GeneratedRegex(@"^\{T\}: Add one mana of any color in your commander's color identity\. When that mana is spent to cast a creature spell that shares a creature type with your commander, scry ([1-9][0-9]*)\.$")]
    private static partial Regex Line();

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        Line().Match(text) is { Success: true } match ? new LineReading(Name, match.Groups[1].Value) : null;

    protected override string? PrintLine(LineReading reading) =>
        int.TryParse(reading.Parameters, out var count) && count > 0 && count.ToString() == reading.Parameters
            ? $"{Head}{count}." : null;

    /// <summary>One <see cref="TapManaDef"/> with no printed output: its set is the commander's color identity and its
    /// rider scries <c>count</c>.</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null && CountOf(reading) is { } count
            ? Seq.Of<AbilityDef>(Frame(count))
            : null;

    private static int? CountOf(LineReading reading) =>
        int.TryParse(reading.Parameters, out var count) && count > 0 && count.ToString() == reading.Parameters ? count : null;

    private static TapManaDef Frame(int count) =>
        new(default, Set: new ManaOutputSet.CommanderIdentity(), Rider: new ManaRiderDef.ScryWhenCreatureSharesType(count));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is TapManaDef { Rider: ManaRiderDef.ScryWhenCreatureSharesType { Count: > 0 } rider } tap && tap == Frame(rider.Count)
            ? new AbilitySourceCall(
                $"WithAbility(new TapManaDef(default, Set: new ManaOutputSet.CommanderIdentity(), Rider: new ManaRiderDef.ScryWhenCreatureSharesType({rider.Count})))")
            : null;
}
