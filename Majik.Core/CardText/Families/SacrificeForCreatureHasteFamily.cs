using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>A fixed mana payment and self-sacrifice grant haste to the creatures
/// the ability's controller has when it resolves (CR 602.2, 608.2h, 611.2c, 702.10).</summary>
public sealed class SacrificeForCreatureHasteFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "sacrifice-for-creature-haste";
    private const string Enchantment = "this enchantment";
    internal const string Printed = "{1}, Sacrifice this enchantment: Creatures you control gain haste until end of turn.";
    private const string Parameters = "{1};haste";

    public SacrificeForCreatureHasteFamily()
        : base(FamilyName, "CR 201.5", "CR 514.2", "CR 601.2h", "CR 602.2", "CR 611.2c", "CR 613.1f", "CR 702.10") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349070785",
            Form = ProofForm.Scenarios,
        };

    private static ActivatedAbilityDef Frame() => new(
        Seq.Of<CostDef>(new CostDef.Mana("{1}"), new CostDef.SacrificeSelf(Enchantment)), [],
        new EffectDef.GrantKeywords(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl)),
            Seq.Of(new AbilityDef.Keyword("Haste")), DurationDef.UntilEndOfTurn),
        TimingDef.AnyTime);

    internal static ActivatedAbilityDef? ReadFrame(CardEntity card, PrintedLine printed) =>
        printed.Text == Printed && printed.Face is null && LineText.HasOneFace(card) && LineText.IsA(card, "Enchantment")
            && Grammar.Engine.ReadLine<ActivatedAbilityDef>(printed, card, out _) is { } frame
            && IsFrame(frame) && Render(frame) == Printed ? frame : null;

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        ReadFrame(card, printed) is not null ? new LineReading(Name, Parameters, Enchantment) : null;

    protected override string? SelfOf(CardEntity? card) => Enchantment;

    private bool IsOwn(LineReading reading) =>
        reading.Family == Name && reading is { Parameters: Parameters, Self: Enchantment, Rest: null };

    protected override string? PrintLine(LineReading reading) => IsOwn(reading) ? Render(Frame()) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => IsOwn(reading) ? Seq.Of<AbilityDef>(Frame()) : null;

    private static string Render(ActivatedAbilityDef frame) => Grammar.Engine.Start().Render(NodeKind.Ability, frame);

    private static bool IsFrame(ActivatedAbilityDef frame) =>
        frame.Costs is [CostDef.Mana { Cost: "{1}" }, CostDef.SacrificeSelf { PrintedReference: Enchantment }]
        && frame == Frame();

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not ActivatedAbilityDef frame || !IsFrame(frame)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (frame.Effect.SourceIn(writer) is not { } effect) return null;
        var costs = frame.Costs.Select(cost => ActivationCostSource.Write(cost, cardName, writer.Namespaces)).ToArray();
        return costs.Any(cost => cost is null) ? null
            : AbilitySourceCall.Needing($"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>({string.Join(", ", costs)}), "
                + $"[], {effect}, TimingDef.AnyTime))", [.. writer.Namespaces]);
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && IsFrame(frame) ? Render(frame) : null;
}
