using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>"When there are four or more page counters on this artifact" and "When this artifact has twenty or more
    /// charge counters on it": a state trigger (CR 603.8). It watches the number of counters on its own source (CR 122.1),
    /// not an event, and does not trigger again while a firing of the same object waits or is on the stack.</summary>
    /// <param name="Counter">The counter counted.</param>
    /// <param name="AtLeast">How many it takes, two or more.</param>
    /// <param name="PrintedReference">The words that name the source (CR 201.5).</param>
    public sealed record SelfCounterState(CounterType Counter, int AtLeast, string PrintedReference) : TriggerDef
    {
        /// <summary>The form "[source] has N or more ... counters on it", which asks the same as "there are".</summary>
        public bool SaysHas { get; init; }

        internal override string Words => $"has {KeywordActionLineFamily.Words[AtLeast]} or more {Counter.Name.ToLowerInvariant()} counters";

        internal override Referent Referent => Referent.Source;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new StateChangeTriggerCondition(() => source is Permanent bearer && bearer.Counters.Count(Counter) >= AtLeast);
    }
}
