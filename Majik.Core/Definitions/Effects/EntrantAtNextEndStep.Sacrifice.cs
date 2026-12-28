using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;

namespace Majik.Core.Definitions;

public abstract partial record EntrantAtNextEndStep
{
    /// <summary>Which printed sentence names the same entered object (CR 603.7c).</summary>
    public enum SacrificeSubject { It, ThatCreature, TheCreature, ThatArtifact, CreatureAfterTiming }

    /// <summary>At the next end step the resolving ability's controller sacrifices this entrant if they still control it
    /// (CR 513.2, 603.7c–e, 701.21a).</summary>
    public sealed record Sacrifice(SacrificeSubject Subject) : EntrantAtNextEndStep
    {
        private const string Timing = " at the beginning of the next end step";
        internal const string It = ". Sacrifice it" + Timing;
        internal const string ThatCreature = ". Sacrifice that creature" + Timing;
        internal const string TheCreature = ". Sacrifice the creature" + Timing;
        internal const string ThatArtifact = ". Sacrifice that artifact" + Timing;
        internal const string CreatureAfterTiming = ". At the beginning of the next end step, sacrifice that creature";

        internal override bool RemovesEntrant => true;
        internal override int LeavingValue(ICard card) => -SacrificeTradePolicy.CardValue(card);
        internal override string Rider => Subject switch
        {
            SacrificeSubject.It => It,
            SacrificeSubject.ThatCreature => ThatCreature,
            SacrificeSubject.TheCreature => TheCreature,
            SacrificeSubject.ThatArtifact => ThatArtifact,
            SacrificeSubject.CreatureAfterTiming => CreatureAfterTiming,
            _ => throw new ArgumentOutOfRangeException(nameof(Subject)),
        };

        internal override string Source => $"new EntrantAtNextEndStep.Sacrifice(EntrantAtNextEndStep.SacrificeSubject.{Subject})";

        // The ability on the stack reads as the card's own sentence.
        internal override TriggerProgram.NextEndStepProgram Program(DateTime created) =>
            new TriggerProgram.NextEndStepSacrificeProgram(created, Rider[". ".Length..]);
    }
}
