using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    [Flags]
    internal enum AssignmentWording
    {
        Default = 0,
        ThoseCards = 1,
        Other = 2,
        Bare = 4,
        Inline = 8,
        Then = 16,
    }

    /// <summary>Reserve cards for the hand, then move the printed complement in the same event
    /// (CR 603.2c, 608.2c, 609.3). The look and keep amounts are determined as this instruction begins (CR 608.2h).</summary>
    internal sealed record LookAssignments(QuantityDef Count, QuantityDef Keep, LookRemainder Remainder) : EffectDef
    {
        internal AssignmentWording Wording { get; init; }
        internal bool UpTo { get; init; }
        internal bool Domain { get; init; }
        internal bool Reveal { get; init; }
        internal CostSpellFilter? Kind { get; init; }

        internal override BotIntent Intent => BotIntent.CardAdvantage;
        internal override bool ReadsAnnouncedX => Count.XMultiplier is > 0 || Keep.XMultiplier is > 0;
        internal override TriggerOffer EventAmountNeeds => Count.EventAmountOffer | Keep.EventAmountOffer;
        internal override bool HasInstructionValue => true;

        internal override int InstructionValue(GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            TopSelection.Gain(game, this, source);

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Count.SourceIn(writer) is not { } count || Keep.SourceIn(writer) is not { } keep) return null;
            var kind = Kind is null ? null : CardKindPhrase.SourceIn(Kind, writer);
            if (Kind is not null && kind is null) return null;
            var source = $"new EffectDef.LookAssignments({count}, {keep}, EffectDef.LookRemainder.{Remainder})";
            var wording = Wording == AssignmentWording.Default ? null : "Wording = " + string.Join(" | ",
                Enum.GetValues<AssignmentWording>().Where(value => value != 0 && Wording.HasFlag(value))
                    .Select(value => $"EffectDef.AssignmentWording.{value}"));
            string?[] attributes = [wording, UpTo ? "UpTo = true" : null, Domain ? "Domain = true" : null,
                Reveal ? "Reveal = true" : null, kind is null ? null : $"Kind = {kind}"];
            return attributes.All(value => value is null) ? source
                : source + $" {{ {string.Join(", ", attributes.OfType<string>())} }}";
        }

        /// <summary>The cards that would go to the hand, as far as the library reaches (CR 609.3).</summary>
        internal int CardsKept(LibraryTakeProbe probe, Player player) =>
            ReferenceEquals(player, probe.Controller) ? CardsKept(probe.Context(), player) : 0;

        private int CardsKept(EffectContext context, Player player) =>
            Math.Clamp(Keep.Evaluate(context), 0, CardsSeen(context, player));

        private int CardsSeen(EffectContext context, Player player) =>
            Math.Clamp(Count.Evaluate(context), 0, player.Zones.Library.Count);

        /// <summary>What leaves the library: the kept cards, and the rest too unless it goes to the bottom. None of it is
        /// drawn, so taking the last card doesn't lose the game by itself (CR 704.5b).</summary>
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player)
        {
            if (probe.DrawsOnly || !ReferenceEquals(player, probe.Controller)) return 0;
            var context = probe.Context();
            return Remainder is LookRemainder.ChosenBottom or LookRemainder.RandomBottom
                ? CardsKept(context, player) : CardsSeen(context, player);
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var count = Math.Max(0, Count.Evaluate(context));
            var keep = Math.Max(0, Keep.Evaluate(context));
            // "You may reveal ... and put it into your hand. Put the rest ..." is two sentences: the kept card has moved
            // before the rest is ordered (CR 608.2c). One sentence that keeps some and puts the rest elsewhere is one move.
            _ = await new LibrarySelection(count, Kind, Reveal, Remainder, UpTo ? 0 : keep, keep,
                OrderAfterTake: Kind is not null && UpTo).Resolve(context).ConfigureAwait(false);
        }
    }
}
