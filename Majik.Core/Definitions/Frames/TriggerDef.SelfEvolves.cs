using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>One firing when this creature evolves (CR 702.100b).</summary>
    public sealed record SelfEvolves(string PrintedReference = "this creature") : TriggerDef
    {
        internal override Referent Referent => Referent.Source;
        internal override string Words => $"{PrintedReference} evolves";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CreatureEvolvedEvent>((e, _) =>
                ReferenceEquals(e.Creature, source) && source is Permanent current && e.Object == current.Ref);
    }
}
