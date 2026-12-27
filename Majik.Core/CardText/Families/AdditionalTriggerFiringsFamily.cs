using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.2d, 611.3a — more firings when a cast or copy of your instant or sorcery causes a permanent to trigger.</summary>
public sealed class AdditionalTriggerFiringsFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string FamilyName = "additional-trigger-firings";
    private const string Wording = "If you casting or copying an instant or sorcery spell causes a triggered ability of a "
        + "permanent you control to trigger, that ability triggers an additional time.";
    private static readonly RuleEffects.CastOrCopyTriggerCount Frame = RuleEffects.StaticCastOrCopyTriggerCount();
    private static readonly LineReading Reading = new(FamilyName, "your instant or sorcery cast or copy");

    protected override IReadOnlyList<string> RequiredWords { get; } = ["that ability triggers an additional time."];

    public AdditionalTriggerFiringsFamily() : base(FamilyName, "CR 603.2d", "CR 611.3a", "CR 613.11") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=357973236",
            Form = ProofForm.Scenarios,
        };

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text == Wording && card is { Faces.Count: 0 } && LineText.HasOneFace(card)
            && !LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery") ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Wording : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == Reading ? Seq.Of<AbilityDef>(Frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is RuleEffects.CastOrCopyTriggerCount frame && frame == Frame
            ? AbilitySourceCall.Needing("WithAbility(RuleEffects.StaticCastOrCopyTriggerCount())", "Majik.Core.Effects")
            : null;
}
