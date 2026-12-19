using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A printed line that is one activated ability which lets its controller play the card its permanent exiled with hideaway, if a
/// condition holds as it resolves (CR 602.1, 702.75a, 607.2a, 608.2c, 608.2g): "{G}, {T}: You may play the exiled card without
/// paying its mana cost if creatures you control have total power 10 or greater." The costs are paid as the ability is activated
/// (CR 602.2b), by the shared cost nodes, whether or not the condition will hold; the condition, the offer and the play happen as it
/// resolves (<see cref="EffectDef.PlayExiledCard"/>). Only a line with a condition is read, and only a condition that one of the
/// condition families reads.
/// </summary>
/// <remarks>
/// The citation is "partition;costs;condition", with "+" between costs and the condition as the card words it after "if ". The
/// partition names which condition: <see cref="TotalPower"/>, <see cref="OpponentDamage"/>, <see cref="Attacked"/>,
/// <see cref="NoCardsInHand"/>, <see cref="LibrarySize"/> or <see cref="Controls"/>. The unconditional line of a card that hides
/// a card and the "Then if" lines of triggered abilities (#5662 step 3) are other lines.
/// </remarks>
public sealed class PlayExiledCardActivationFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "play-exiled-card-activation";

    public const string TotalPower = "total-power";
    public const string OpponentDamage = "opponent-damage";
    public const string Attacked = "attacked";
    public const string NoCardsInHand = "no-cards-in-hand";
    public const string LibrarySize = "library-size";
    public const string Controls = "controls";

    private const string Access = ": You may play the exiled card without paying its mana cost";

    public PlayExiledCardActivationFamily() : base(FamilyName, "CR 602.1", "CR 602.2b", "CR 608.2c", "CR 608.2g", "CR 118.9",
        "CR 305.1", "CR 305.2b", "CR 305.3", "CR 607.2a", "CR 702.75a") => Info = Info with
    {
        Item = "Majik-Gaming/majik#5662",
        Partitions = [TotalPower, OpponentDamage, Attacked, NoCardsInHand, LibrarySize, Controls],
    };

    public static string PartitionOf(LineReading reading) => reading.Parameters.Split(';')[0];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        // Every other line is rejected on an ordinal search, before the grammar runs.
        if (card is null || !text.Contains(Access, StringComparison.Ordinal) || card.Faces.Count != 0 || !LineText.HasOneFace(card)
            || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
            return null;
        // A line of a section (a level, a chapter, a mode) is not an ability the card has as printed (CR 716.2a, 700.2).
        if (PrintedLines.Of(card).Any(l => l.Number > 0 && l.RecordText == text && !LineText.IsUnconditional(l))) return null;
        return Grammar.Engine.ReadLine<ActivatedAbilityDef>(text, card, out _) is { } frame
            && Render(frame) == text && ParametersOf(frame) is { } parameters && FrameOf(parameters) == frame
                ? new LineReading(Name, parameters)
                : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && FrameOf(reading.Parameters) is { } frame ? Render(frame) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        FrameOf(reading.Parameters) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ActivatedAbilityDef frame && Owns(frame) ? Write(frame, cardName) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && Owns(frame) ? Render(frame) : null;

    private static bool Owns(ActivatedAbilityDef frame) => ParametersOf(frame) is { } parameters && FrameOf(parameters) == frame;

    private static string Render(ActivatedAbilityDef frame) => Grammar.Engine.Start().Render(NodeKind.Ability, frame);

    private static string? PartitionOf(ConditionDef condition) => condition switch
    {
        ConditionDef.CreaturesYouControlTotalPower => TotalPower,
        ConditionDef.AnOpponentWasDealtDamage => OpponentDamage,
        ConditionDef.YouAttackedWithAtLeast => Attacked,
        ConditionDef.EachPlayerHasNoCardsInHand => NoCardsInHand,
        ConditionDef.ALibraryHasAtMost => LibrarySize,
        ConditionDef.YouControlAtLeast => Controls,
        _ => null,
    };

    // The citation of a frame, or null when it is not one conditioned access to the exiled card.
    private static string? ParametersOf(ActivatedAbilityDef frame)
    {
        if (frame is not { Effect: EffectDef.PlayExiledCard { If: { } condition }, Targets.Count: 0 } || frame.Timing != TimingDef.AnyTime
            || PartitionOf(condition) is not { } partition)
            return null;
        var renderer = Grammar.Engine.Start();
        var costs = frame.Costs.Select(cost => renderer.Render(NodeKind.Cost, cost)).ToArray();
        var words = renderer.Render(NodeKind.Condition, condition);
        // A record's proofs are separated by commas, a citation's parts by semicolons, costs by plus signs.
        if (costs.Any(cost => cost.IndexOfAny([',', '+', ';']) >= 0) || words.IndexOfAny([',', ';', '(', ')']) >= 0) return null;
        return $"{partition};{string.Join('+', costs)};{char.ToLowerInvariant(words[0])}{words[1..]}";
    }

    /// <summary>The frame a citation's parameters stand for, or null when they are not ones the family reads.</summary>
    internal static ActivatedAbilityDef? FrameOf(string parameters)
    {
        var parts = parameters.Split(';');
        if (parts.Length != 3 || Array.IndexOf([TotalPower, OpponentDamage, Attacked, NoCardsInHand, LibrarySize, Controls], parts[0]) < 0)
            return null;
        var grammar = Grammar.Engine.Start();
        var costs = new List<CostDef>();
        foreach (var part in parts[1].Split('+'))
        {
            if (grammar.Read<CostDef>(NodeKind.Cost, new Phrase(part, Host)) is not { } cost) return null;
            costs.Add(cost);
        }

        if (grammar.Read<EffectDef>(NodeKind.Effect, new Phrase($"You may play the exiled card without paying its mana cost if {parts[2]}", Host))
                is not EffectDef.PlayExiledCard { If: { } condition } effect || PartitionOf(condition) != parts[0]) return null;
        var frame = new ActivatedAbilityDef(new Seq<CostDef>(costs), Seq<TargetSpec>.Empty, effect, TimingDef.AnyTime);
        // A cost or a condition with no spelling in a definition is one no card can be written with.
        return Write(frame, "") is null ? null : frame;
    }

    private static readonly CardEntity Host = new() { Name = "Source", TypeLine = "Land" };

    /// <summary>The C# of the frame, or null when a cost or the condition of it has no spelling.</summary>
    internal static AbilitySourceCall? Write(ActivatedAbilityDef frame, string cardName)
    {
        if (frame is not { Effect: EffectDef.PlayExiledCard { If: { } condition }, Targets.Count: 0 } || frame.Timing != TimingDef.AnyTime) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal) { "Majik.Core.Targeting" };
        if (Condition(condition, namespaces) is not { } when) return null;
        var costs = new List<string>(frame.Costs.Count);
        foreach (var cost in frame.Costs)
        {
            if (ActivationCostSource.Write(cost, cardName, namespaces) is not { } source) return null;
            costs.Add(source);
        }

        return AbilitySourceCall.Needing(
            $"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>({string.Join(", ", costs)}),\n"
            + "            Seq<TargetSpec>.Empty,\n"
            + $"            new EffectDef.PlayExiledCard({when}), TimingDef.AnyTime))",
            [.. namespaces]);
    }

    private static string? Condition(ConditionDef condition, SortedSet<string> namespaces)
    {
        switch (condition)
        {
            case ConditionDef.CreaturesYouControlTotalPower power:
                return $"new ConditionDef.CreaturesYouControlTotalPower({DefinitionLiterals.Number(power.AtLeast)})";
            case ConditionDef.AnOpponentWasDealtDamage damage:
                return $"new ConditionDef.AnOpponentWasDealtDamage({DefinitionLiterals.Number(damage.AtLeast)})";
            case ConditionDef.YouAttackedWithAtLeast attacked:
                return $"new ConditionDef.YouAttackedWithAtLeast({DefinitionLiterals.Number(attacked.Creatures)})";
            case ConditionDef.EachPlayerHasNoCardsInHand:
                return "new ConditionDef.EachPlayerHasNoCardsInHand()";
            case ConditionDef.ALibraryHasAtMost library:
                return $"new ConditionDef.ALibraryHasAtMost({DefinitionLiterals.Number(library.AtMost)})";
            case ConditionDef.YouControlAtLeast controls when TargetSpecSource.WriteFilter(controls.Filter) is { } filter:
                namespaces.UnionWith(["Majik.Core.Targeting", "Majik.Core.Cards.Types", .. TargetSpecSource.NamespacesOf(filter)]);
                return $"new ConditionDef.YouControlAtLeast({DefinitionLiterals.Number(controls.Count)}, {filter})";
            default:
                return null;
        }
    }
}
