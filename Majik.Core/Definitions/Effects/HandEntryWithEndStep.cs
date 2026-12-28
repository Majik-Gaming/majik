using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Simulation;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>One optional hand entry followed by an instruction about that entrant at the next end step
    /// (CR 400.7, 513.2, 603.7). Only a committed entry creates the delayed ability.</summary>
    public sealed record HandEntryWithEndStep(MayPutFromHand Entry, EntrantAtNextEndStep Delayed) : EffectDef
    {
        internal override BotIntent Intent => Entry.Intent;
        internal override TriggerOffer EventAmountNeeds => Entry.EventAmountNeeds;
        internal override Func<GameContext, object, bool> WouldChangeSource => Delayed is EntrantAtNextEndStep.Sacrifice
            ? (game, _) => HandEntryPolicy.Best(Entry.Eligible(game.Self, (Entry.MaximumManaValue as QuantityDef.Fixed)?.Value),
                optional: true, counters: null, untappedHaste: Entry.HasteDuration is not null && !Entry.EntersTapped,
                delayed: Delayed) is not null
            : Entry.WouldChangeSource;

        // At resolution this instruction performs the entry. Any reflexive draw has its own stack object.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Entry.CardsTakenFromLibrary(probe, player);

        public override bool TakesLife() => Entry.TakesLife();

        public override int LifeChange(LibraryTakeProbe probe, Player player) => Entry.LifeChange(probe, player);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            HandEntryEndStepWords.Accepts(this) && Entry.SourceIn(writer) is { } entry
                ? $"new EffectDef.HandEntryWithEndStep({entry}, {Delayed.Source})"
                : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.SourceCard is not { } source) return;
            var resolution = context.Resolution;
            if (await Entry.ResolveWithEntrant(context, Delayed).ConfigureAwait(false) is { } entrant)
                NextEndStep.ForEntrant(resolution, source, entrant, Delayed);
        }
    }
}

/// <summary>The instruction of a delayed ability about the object put onto the battlefield (CR 603.7c).</summary>
public abstract partial record EntrantAtNextEndStep : IDefinitionData
{
    private protected EntrantAtNextEndStep() { }

    internal virtual bool RemovesEntrant => false;

    /// <summary>What a bot counts for losing <paramref name="card"/> this way: what the rider gives for it, less what the card
    /// was worth in its owner's hand. The choice counts what the entrant does before then.</summary>
    internal virtual int LeavingValue(ICard card) => 0;

    internal abstract string Rider { get; }
    internal abstract string Source { get; }
    internal abstract TriggerProgram.NextEndStepProgram Program(DateTime created);

    /// <summary>Put the entrant on the bottom of its owner's library and trigger a draw when the move happens
    /// (CR 400.3, 603.12, 614.6).</summary>
    public sealed record BottomThenDraw : EntrantAtNextEndStep
    {
        internal const string Instruction =
            "At the beginning of the next end step, put it on the bottom of your library. When you do, draw a card";
        internal const string Sentence = ". " + Instruction;

        internal override bool RemovesEntrant => true;
        internal override int LeavingValue(ICard card) =>
            CreatureSacrificeActivationPolicy.PointsPerCard - SacrificeTradePolicy.CardValue(card);

        internal override string Rider => Sentence;
        internal override string Source => "new EntrantAtNextEndStep.BottomThenDraw()";

        internal override TriggerProgram.NextEndStepProgram Program(DateTime created) =>
            new TriggerProgram.NextEndStepBottomThenDrawProgram(created, Instruction);
    }
}
