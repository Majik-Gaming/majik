namespace Majik.Core.Definitions;

/// <summary>An anchor word that can be chosen as a permanent enters (CR 614.12c, 607.2m).</summary>
public enum EntryAnchor
{
    Khans,
    Dragons,
}

/// <summary>
/// CR 614.12c, 607.2m. Choose one of two printed anchor words when this object enters.
/// Each word grants its own trigger, linked to the choice made by these abilities.
/// </summary>
public sealed record LinkedAnchorTriggersDef : FrameDef
{
    public LinkedAnchorTriggersDef(EntryAnchor first, TriggeredAbilityDef firstTrigger,
        EntryAnchor second, TriggeredAbilityDef secondTrigger)
    {
        ArgumentNullException.ThrowIfNull(firstTrigger);
        ArgumentNullException.ThrowIfNull(secondTrigger);
        if (!Enum.IsDefined(first) || !Enum.IsDefined(second) || first == second)
            throw new ArgumentException("Linked anchor words must be supported and distinct.");
        First = first;
        FirstTrigger = firstTrigger;
        Second = second;
        SecondTrigger = secondTrigger;
    }

    public EntryAnchor First { get; }
    public TriggeredAbilityDef FirstTrigger { get; }
    public EntryAnchor Second { get; }
    public TriggeredAbilityDef SecondTrigger { get; }

    internal override ChoiceSlot? Sets => ChoiceSlot.AnchorWord;
    internal override IEnumerable<LinkDef> Reads => FirstTrigger.Reads.Concat(SecondTrigger.Reads);

    internal override void Materialize(FrameBuildContext context)
    {
        new AsEntersChoiceDef(Seq.Of(First, Second), $"{context.Card.Name}: choose {First} or {Second}.").Materialize(context);
        MaterializeTrigger(First, FirstTrigger, context);
        MaterializeTrigger(Second, SecondTrigger, context);
    }

    private static void MaterializeTrigger(EntryAnchor anchor, TriggeredAbilityDef trigger, FrameBuildContext context) =>
        (trigger with { When = new TriggerDef.AnchorSelected(anchor, trigger.When) })
        .Materialize(context);
}
