using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText;

namespace Majik.Core.Api.Tests.Families.Fixtures;

/// <summary>
/// The worked example of a whole-line proof (<see cref="WholeLineProof{TFamily}"/>): "When this creature enters, you gain
/// N life." on a creature, in two partitions so the sweeps have one each. It is audited with the node families, but it is
/// no family of the engine: it claims no line of the pool (<see cref="FamilyRegistry.LineFamilies"/>). The line names
/// nothing a reading leaves out, so <c>Self</c> and <c>Rest</c> are always null. It is proved by
/// <see cref="EntersGainLifeLineFixtureProofTests"/>.
/// </summary>
public sealed partial class EntersGainLifeFixtureFamily : WholeLineFamily
{
    public const string FamilyId = "line." + FamilyName;
    public const string FamilyName = "fixture-enters-gain-life";

    /// <summary>The partition of a gain under 4 life.</summary>
    public const string Small = "under 4";

    /// <summary>The partition of a gain of 4 life or more.</summary>
    public const string Large = "4 or more";

    [GeneratedRegex(@"^When ~ enters, you gain (\d+) life\.$")]
    private static partial Regex Line();

    public EntersGainLifeFixtureFamily() : base(FamilyName, "CR 603.6a", "CR 119.3")
    {
        Info = Info with { Form = ProofForm.Scenarios, Item = "Majik-Gaming/majik#5883", Partitions = [Small, Large] };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.HasOneFace(card) && LineText.IsA(card, "Creature")
        && Line().Match(Normalised(LineText.Bare(text), card)) is { Success: true } m
        && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) && amount > 0
            ? new LineReading(Name, amount.ToString(CultureInfo.InvariantCulture))
            : null;

    protected override string? PrintLine(LineReading reading) =>
        int.TryParse(reading.Parameters, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) && amount > 0
            ? $"When this creature enters, you gain {amount} life."
            : null;
}

/// <summary>The proof of the fixture family: the gain as a spell's effect in a scene with nothing else (the frame of
/// <see cref="GainLifeFixtureProof"/>), for every amount the pool prints.</summary>
public class EntersGainLifeFixtureProof : WholeLineProof<EntersGainLifeFixtureFamily>
{
    private static readonly CardEntity Creature = new() { Name = "Fixture Cleric", TypeLine = "Creature — Cleric" };

    public static int Amount(LineReading node) => int.Parse(node.Parameters, CultureInfo.InvariantCulture);

    public override string PartitionOf(LineReading node) =>
        Amount(node) < 4 ? EntersGainLifeFixtureFamily.Small : EntersGainLifeFixtureFamily.Large;

    protected override CardEntity Host(LineReading node) => Creature;

    public override void Arrange(LineReading node, Scene scene)
    {
        // Nothing beyond the slots: the instruction needs no object and no resource.
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        if (!omitLine)
            game.PushSpell(scene.You, game.Game.CreateCard(scene.You, "Shock"), new GainLifeNode(Amount(node)).Effect(scene.You));
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        FluentAssertions.AssertionExtensions.Should(after[0].Life).Be(before[0].Life + Amount(node), "the controller gains exactly that much");
        ScenarioKit.Unchanged(before, after, 1);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node) =>
    [
        node with { Parameters = (Amount(node) + 1).ToString(CultureInfo.InvariantCulture) },
        node with { Parameters = (Amount(node) - 1).ToString(CultureInfo.InvariantCulture) },
    ];
}
