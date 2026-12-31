using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Keywords;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.38, 608.2c. "Starting with you, each player votes for [a] or [b]": the players vote, then the follow-up
    /// instruction reads the counts (<see cref="QuantityDef.VotesFor"/>).</summary>
    public sealed record Vote(Seq<string> Options, EffectDef Then) : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Then.EventAmountNeeds;

        public Seq<string> Options { get; } = CheckOptions(Options);

        public EffectDef Then { get; } = Then ?? throw new ArgumentNullException(nameof(Then));

        private static Seq<string> CheckOptions(Seq<string> options)
        {
            if (options.Count < 2 || options.Any(string.IsNullOrWhiteSpace)
                || options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Count)
                throw new ArgumentException("A vote has at least two different, named choices.", nameof(options));
            return options;
        }

        internal override BotIntent Intent => Then.Intent;

        internal override bool ReadsAnnouncedX => Then.ReadsAnnouncedX;

        internal override bool ReadsCastSpellPower => Then.ReadsCastSpellPower;

        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Then.CausesWatchedAction(trigger);

        internal override bool ContainsModalChoice => Then.ContainsModalChoice;

        internal override IEnumerable<LinkDef> Links => Then.Links;

        internal override string? SelfWords => Then.SelfWords;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Then.CardsTakenFromLibrary(probe, player);

        public override bool TakesLife() => Then.TakesLife();

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Math.Min(0, Then.LifeChange(probe, player));

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Then.SourceIn(writer) is not { } then) return null;
            var options = string.Join(", ", Options.Select(DefinitionLiterals.Literal));
            return $"new EffectDef.Vote(Seq.Of({options}),\n                {then})";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var controller = context.Controller;
            var tally = await VoteAction.RunAsync(context.Resolution, controller, [.. Options],
                $"Vote for {string.Join(" or ", Options)}.").ConfigureAwait(false);
            // CR 800.4a — the spell of a player who has left has left with them.
            if (!controller.HasLost) await Then.Resolve(context.WithVotes(tally)).ConfigureAwait(false);
        }
    }
}
