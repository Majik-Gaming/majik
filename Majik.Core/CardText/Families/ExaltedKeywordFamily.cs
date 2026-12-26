using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A line that is wholly the keyword exalted, once or more, on a permanent card (CR 702.83a: "Whenever a creature you control
/// attacks alone, that creature gets +1/+1 until end of turn"). The ability is read on any permanent, creature or not, and each
/// instance triggers separately (CR 113.2c, 603.2), so the reading is the number of instances printed. Reminder text is not rules text
/// (CR 207.2). A line that grants exalted, a line with another keyword and a list that does not begin "Exalted" are not this
/// family's. The parameters are the number of instances, in decimal.
/// </summary>
public sealed class ExaltedKeywordFamily : WholeLineFamily
{
    private const string First = "Exalted";
    private const string Next = "exalted";

    private static readonly string[] PermanentTypes = ["Creature", "Artifact", "Enchantment", "Land", "Planeswalker", "Battle"];

    public ExaltedKeywordFamily() : base("exalted", "CR 702.83a", "CR 702.83b", "CR 506.5", "CR 113.2c", "CR 603.2", "CR 207.2") => Info = Info with
    {
        Item = "Majik-Gaming/majik#5963",
        Form = ProofForm.Scenarios,
    };

    private static readonly string[] Required = [First];

    protected override IReadOnlyList<string> RequiredWords => Required;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || !IsAPermanent(card)) return null;
        var parts = LineText.Bare(text).Split(", ");
        // A printed list capitalises its first keyword only (CR 702 templating).
        return parts[0] == First && parts.Skip(1).All(p => p == Next)
            ? new LineReading(Name, parts.Length.ToString(CultureInfo.InvariantCulture))
            : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        InstancesOf(reading) is { } n ? string.Join(", ", Enumerable.Repeat(Next, n - 1).Prepend(First)) : null;

    /// <summary>One keyword for each printed instance (CR 113.2c).</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && InstancesOf(reading) is { } n
            ? new Seq<AbilityDef>(Enumerable.Repeat((AbilityDef)new AbilityDef.Keyword(First), n))
            : null;

    private static bool IsAPermanent(CardEntity card) => PermanentTypes.Any(type => LineText.IsA(card, type));

    // The count a reading carries, or null when it carries something else: "0" and "01" are no count.
    private static int? InstancesOf(LineReading reading) =>
        reading.Self is null && reading.Rest is null
        && int.TryParse(reading.Parameters, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
        && n > 0 && reading.Parameters == n.ToString(CultureInfo.InvariantCulture)
            ? n
            : null;
}
