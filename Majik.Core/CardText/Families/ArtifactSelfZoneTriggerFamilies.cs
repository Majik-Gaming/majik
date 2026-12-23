using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>An artifact destroys the one permanent its entry trigger targets (CR 603.6a, 608.2b, 701.8).</summary>
public sealed class ArtifactEntryDestroyPermanentFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "artifact-entry-destroy-permanent";
    internal const string ThisArtifact = "this artifact";
    internal const string ProjectItem = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349134117";
    private const string Wording = "When this artifact enters, destroy target permanent.";
    private static readonly TargetSpec Permanent = TargetPhraseFamily.Describe(
        new TargetSpec(Selector.Permanents(ObjectFilter.Any), 1, 1, TargetRules.None));
    private static readonly TriggeredAbilityDef Frame = new(new TriggerDef.EntersSelf(ThisArtifact),
        new EffectDef.Destroy(new Affected.Target(0)), Seq.Of(Permanent));

    public ArtifactEntryDestroyPermanentFamily() : base(FamilyName, "CR 603.6a", "CR 608.2b", "CR 701.8") =>
        Info = Info with { Item = ProjectItem };

    internal static bool IsArtifactParagraph(PrintedLine printed, CardEntity card) =>
        printed.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card) && LineText.IsA(card, "Artifact");

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        text == Wording && IsArtifactParagraph(printed, card) ? new(Name, "permanent", ThisArtifact) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Family: FamilyName, Parameters: "permanent", Self: ThisArtifact, Rest: null } ? Wording : null;

    protected override string SelfOf(CardEntity? card) => ThisArtifact;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is not null ? Seq.Of<AbilityDef>(Frame) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => ability == Frame ? Wording : null;

    /// <summary>The frame this family writes, which the triggered family leaves to it.</summary>
    internal static bool Owns(TriggeredAbilityDef frame) => frame == Frame;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability == Frame ? WriteFrame(Frame, cardName) : null;

    internal static AbilitySourceCall? WriteFrame(TriggeredAbilityDef frame, string cardName)
    {
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }
}

/// <summary>An artifact's leave trigger returns its own new graveyard object (CR 400.7e, 603.6c, 603.10a).</summary>
public sealed class ArtifactGraveyardReturnFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "artifact-graveyard-return";
    private const string Self = ArtifactEntryDestroyPermanentFamily.ThisArtifact;
    private const string Wording = "When this artifact is put into a graveyard from the battlefield, return it to its owner's hand.";
    // CR 700.4. The long printed wording uses the same event as "dies".
    private static readonly TriggeredAbilityDef Frame =
        new(new TriggerDef.DiesSelf(Self), new EffectDef.ReturnDepartedSourceToHand());

    public ArtifactGraveyardReturnFamily() : base(FamilyName, "CR 400.3", "CR 400.7e", "CR 603.6c", "CR 603.10a") =>
        Info = Info with { Item = ArtifactEntryDestroyPermanentFamily.ProjectItem };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        text == Wording && ArtifactEntryDestroyPermanentFamily.IsArtifactParagraph(printed, card)
            ? new(Name, "owners-hand", Self) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Family: FamilyName, Parameters: "owners-hand", Self: Self, Rest: null } ? Wording : null;

    protected override string SelfOf(CardEntity? card) => Self;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is not null ? Seq.Of<AbilityDef>(Frame) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => ability == Frame ? Wording : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability == Frame ? ArtifactEntryDestroyPermanentFamily.WriteFrame(Frame, cardName) : null;
}
