using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;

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
        FirstTrigger = firstTrigger with { RequiredAnchor = first };
        Second = second;
        SecondTrigger = secondTrigger with { RequiredAnchor = second };
    }

    public EntryAnchor First { get; }
    public TriggeredAbilityDef FirstTrigger { get; }
    public EntryAnchor Second { get; }
    public TriggeredAbilityDef SecondTrigger { get; }

    /// <summary>For a player choosing a word as <paramref name="entering"/> enters: how many of their permanents
    /// <paramref name="word"/>'s trigger watches for, and whether it watches them enter. Zero for a trigger on
    /// anything but a permanent entering or leaving.</summary>
    public (int Count, bool OnEntering) Watched(EntryAnchor word, Player you, ICard entering)
    {
        var when = (word == First ? FirstTrigger : SecondTrigger).When;
        var what = when switch
        {
            TriggerDef.ObjectEnters enters => enters.What,
            TriggerDef.ObjectLeaves leaves => leaves.What,
            _ => null,
        };
        if (what is null) return (0, false);
        var scope = new LiveScope(entering as Permanent, you, null);
        return (you.Zones.Battlefield.GetCards().OfType<Permanent>().Count(one => LiveDefinition.Matches(what, scope, one)),
            when is TriggerDef.ObjectEnters);
    }

    internal override ChoiceSlot? Sets => ChoiceSlot.AnchorWord;
    internal override IEnumerable<LinkDef> Reads => FirstTrigger.Reads.Concat(SecondTrigger.Reads);

    internal override void Materialize(FrameBuildContext context)
    {
        new AsEntersChoiceDef(Seq.Of(First, Second), $"{context.Card.Name}: choose {First} or {Second}.").Materialize(context);
        FirstTrigger.Materialize(context);
        SecondTrigger.Materialize(context);
    }
}
