using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A fixed mana payment and tap that gives a target commander lifelink until cleanup
/// (CR 602.2b, 608.2b, 702.15, 903.3, 514.2).</summary>
public sealed class CommanderLifelinkFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "commander-lifelink";
    internal const string Wording = "target commander";
    private const string End = ", {T}: Target commander gains lifelink until end of turn.";
    private static readonly TargetSpec Commander = TargetPhraseFamily.Describe(
        new TargetSpec(Selector.Permanents(new ObjectFilter.IsCommander()), 1, 1, new TargetRules()));

    public CommanderLifelinkFamily() : base(FamilyName, "CR 602.2b", "CR 608.2b", "CR 702.15", "CR 903.3", "CR 514.2") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348879817",
            Form = ProofForm.Scenarios,
            Wordings = [Wording],
        };

    protected override LineReading? ReadPrintedLine(PrintedLine paragraph, CardEntity card, string text) =>
        ReadFrame(card, paragraph) is { Costs: [CostDef.Mana mana, _] } ? new LineReading(Name, mana.Cost) : null;

    // Both callers have verified the printed occurrence before reading the ability syntax.
    internal static ActivatedAbilityDef? ReadFrame(CardEntity card, PrintedLine paragraph)
    {
        var line = paragraph.Text;
        if (!line.EndsWith(End, StringComparison.Ordinal) || paragraph.Face is not null || !LineText.IsA(card, "Land"))
            return null;

        return Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(line, card, out _) is { } frame
            && ManaOf(frame) is { } mana && line == mana + End ? frame : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        ManaOf(reading) is { } mana ? mana + End : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        ManaOf(reading) is { } mana ? Seq.Of<AbilityDef>(Frame(mana)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ManaOf(ability) is { } mana && TargetSpecSource.TryWrite(Commander) is { } target
            ? AbilitySourceCall.Needing(
                $"Activated(static costs => costs.Mana({DefinitionLiterals.Literal(mana)}).Tap(), "
                + $"static targets => targets.Target({target}), EffectDef.Grant(new Affected.Target(0), \"Lifelink\"))",
                "Majik.Core.CardText.Families", "Majik.Core.Targeting")
            : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ManaOf(ability) is { } mana ? mana + End : null;

    private string? ManaOf(LineReading reading) =>
        reading.Family == Name && reading is { Self: null, Rest: null } && ManaCostFamily.IsFixedCost(reading.Parameters)
            ? reading.Parameters : null;

    private static string? ManaOf(AbilityDef ability) => ability is ActivatedAbilityDef
    {
        Costs: [CostDef.Mana mana, CostDef.TapSelf], Targets: [var target],
        Effect: EffectDef.GrantKeywords
        {
            Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null },
            Keywords: [{ Name: "Lifelink", Value: null }],
        } grant,
        FlavorWord: null, Boast: false, MaxSpeed: false, ActivatedFrom: null, SourceParagraph: null, CostsLess: null,
    } frame && target == Commander && frame.Timing == TimingDef.AnyTime && grant.Duration == DurationDef.UntilEndOfTurn
        && ManaCostFamily.IsFixedCost(mana.Cost) ? mana.Cost : null;

    private static ActivatedAbilityDef Frame(string mana) => new(Seq.Of<CostDef>(new CostDef.Mana(mana), new CostDef.TapSelf()),
        Seq.Of(Commander), EffectDef.Grant(new Affected.Target(0), "Lifelink"), TimingDef.AnyTime);
}
