using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>A permanent dies into a named player's graveyard. The source is a different object in a graveyard
/// (CR 400.3, 603.4, 603.6c, 603.10a).</summary>
internal sealed class OwnerGraveyardDepartureRow : TriggerEventRow
{
    internal override string Id => "owner-graveyard-departure";
    internal override ZoneType FunctionsIn => ZoneType.Graveyard;
    internal override bool LooksBack => true;
    internal override bool ReservesRecords => true;
    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectLeaves { GraveyardOf: not null, WatchFromBattlefield: false };
    // CR 113.6b, 603.4: the condition supplies the words that let the source function in this zone.
    internal override bool AcceptsCondition(ConditionDef? condition) =>
        condition is ConditionDef.SourceInZone { Zone: ZoneType.Graveyard };
    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourceGraveyard | TriggerOffer.Once | TriggerOffer.NewToken;
}

internal sealed class SourceInGraveyardConditionRow : TriggerConditionRow
{
    internal override string Id => "source-in-graveyard";
    internal override bool LooksBack => true;
    internal override bool Matches(ConditionDef condition) =>
        condition is ConditionDef.SourceInZone { Zone: ZoneType.Graveyard };
    internal override TriggerOffer Needs(ConditionDef condition) => TriggerOffer.SourceGraveyard;
}

public sealed class SourceInGraveyardConditionFamily : INodeFamily<ConditionDef.SourceInZone>
{
    private const string Words = "This card is in your graveyard";
    private const string OnBattlefield = "This creature is on the battlefield";

    public string Id => "condition.source-in-graveyard";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.SourceInZone);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 400.7", "CR 603.4", "CR 608.2a");

    public ConditionDef.SourceInZone? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text switch
        {
            Words => new(ZoneType.Graveyard),
            OnBattlefield => new(ZoneType.Battlefield),
            _ => null,
        };

    public string Render(ConditionDef.SourceInZone node, IRenderer renderer) =>
        node.Zone switch
        {
            ZoneType.Graveyard => Words,
            ZoneType.Battlefield => OnBattlefield,
            _ => throw new InvalidOperationException("The condition names a different zone."),
        };
}
