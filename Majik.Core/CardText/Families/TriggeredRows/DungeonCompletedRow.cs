using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

internal sealed class DungeonCompletedRow : WatchedTriggerEventRow<TriggerDef.DungeonCompleted>
{
    internal override string Id => "dungeon-completed";
    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.DungeonCompleted()];
    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken;

    internal override EffectDef? ReadSourceInstruction(string words) => ReturnFromGraveyardRow.ReadSource(words);

    // CR 113.6b: an instruction that moves its source out of a specified zone functions there.
    internal override ZoneType ZoneFor(EffectDef effect) =>
        effect is EffectDef.ReturnFromGraveyard { Who: Affected.GraveyardSource, To: ReturnTo.Hand }
            ? ZoneType.Graveyard : ZoneType.Battlefield;

    protected override string SourceIn(TriggerDef.DungeonCompleted trigger, DefinitionSourceWriter writer) =>
        "new TriggerDef.DungeonCompleted()";
}

public sealed class DungeonCompletedTriggerFamily : INodeFamily<TriggerDef.DungeonCompleted>
{
    private const string Head = "Whenever you complete a dungeon";
    public string Id => "trigger.dungeon-completed";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.DungeonCompleted);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 309.7", "CR 603.2", "CR 113.6b");
    public TriggerDef.DungeonCompleted? Read(Phrase phrase, IGrammar grammar) => phrase.Text == Head ? new() : null;
    public string Render(TriggerDef.DungeonCompleted node, IRenderer renderer) => Head;
}
