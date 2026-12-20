using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>One explore for each creature that enters under the controller of this triggered ability.</summary>
public sealed class ControlledCreatureEntryExploreFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "controlled-creature-entry-explore";
    public const string Partition = "enters-controlled-creature";
    private const string Wording = "Whenever a creature you control enters, it explores.";
    private static readonly LineReading Reading = new(FamilyName, Partition);
    private static readonly TriggeredAbilityDef Frame = new(
        new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature)),
        new EffectDef.ExploreTriggeringPermanent());

    public ControlledCreatureEntryExploreFamily() : base(FamilyName, "CR 603.2c", "CR 603.6a", "CR 701.44", "CR 400.7") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349203204",
            Form = ProofForm.Scenarios,
            Partitions = [Partition],
        };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card) && LineText.IsA(card, "Enchantment")
        && text == Wording ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Wording : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == Reading ? Seq.Of<AbilityDef>(Frame) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => Frame.Equals(ability) ? Wording : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (!Frame.Equals(ability)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(Frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces])
            : null;
    }
}
