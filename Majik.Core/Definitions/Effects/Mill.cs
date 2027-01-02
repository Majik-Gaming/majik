using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>The named players mill together (CR 101.4, 603.2c, 701.17a). A mandatory mill takes
    /// what remains in a short library (CR 609.3, 701.17b). Loss comes only after a failed draw (CR 704.5b).</summary>
    public sealed record Mill(Drawers Who, QuantityDef Count, bool ExplicitYou = false) : ResultAction
    {
        internal override EffectDef? AtJoinedTarget(int slot) => Count.ReadsTargetSlot ? null : AboutTargetPlayer(slot);

        internal override Drawers? JoinedPlayerSubject => Who;

        internal override int? TargetPlayerSlot => Who is Drawers.Target target ? target.Slot : null;

        internal override EffectDef? AboutTargetPlayer(int slot) => Who is Drawers.Target ? new Mill(new Drawers.Target(slot), Count) : null;

        public Drawers Who { get; } = Who is Drawers.You or Drawers.Each or Drawers.Target
            or Drawers.TriggeringPlayer or Drawers.DefendingPlayer or Drawers.ObjectController
            ? Who : throw new ArgumentException("Expected a player, target, event player or group.", nameof(Who));
        public QuantityDef Count { get; } = Count ?? throw new ArgumentNullException(nameof(Count));
        public bool ExplicitYou { get; } = !ExplicitYou || Who is Drawers.You ? ExplicitYou
            : throw new ArgumentException("The printed 'you' can name only the controller.", nameof(ExplicitYou));

        internal override TriggerOffer EventAmountNeeds => Count.EventAmountOffer;
        internal override bool ReadsAnnouncedX => Count == QuantityDef.AnnouncedX;
        internal override BotIntent Intent => BotIntent.Mill;
        internal bool HalfLibrary
        {
            get;
            init => field = !value || Who is Drawers.Each { Group: DamagedPlayers.Opponents } && Count is QuantityDef.Fixed { Value: 0 }
                ? value : throw new ArgumentException("Rounded half is read for each opponent's library.");
        }

        internal static Mill OpponentsHalfLibrary() => new(new Drawers.Each(DamagedPlayers.Opponents), QuantityDef.Of(0))
        {
            HalfLibrary = true,
        };

        internal override bool HasInstructionValue => Count is QuantityDef.Fixed;

        internal override void ProjectSequenceWorth(ref SequenceWorth worth) => worth.Add(this);

        internal override int AttackInstructionValue(in AttackInstructionWorth worth) =>
            Count is QuantityDef.Fixed { Value: > 0 } count && worth.Recipient(Who) is { } recipient
                ? MillWorth.For(worth.Actor, recipient, count.Value) : 0;

        internal override int? InstructionTargetValue(GameContext game, object candidate) =>
            Who is Drawers.Target && Count is QuantityDef.Fixed count && candidate is Player player
                ? MillWorth.For(game.Self, player, count.Value) : null;

        internal override bool? PrefersTiedTarget(Player proposed, Player current, int value) =>
            MillWorth.PrefersTie(proposed, current, value);

        internal override int InstructionValue(GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            Who is Drawers.Each { Group: DamagedPlayers.Opponents } && Count is QuantityDef.Fixed count
                ? HalfLibrary ? game.Opponents.Select(player => MillWorth.For(game.Self, player, HalfUp(player))).DefaultIfEmpty().Max()
                    : MillWorth.ForOpponents(game, count.Value)
                : 0;

        internal override string? OptionalQuestion(IReadOnlyList<TargetSpec> targets)
        {
            if (Count is not QuantityDef.Fixed count || MillEffectFamily.CountWords(count.Value) is not { } cards) return null;
            return Who switch
            {
                Drawers.You => $"mill {cards}",
                Drawers.Target when targets is [var target] => $"have {target.Description} mill {cards}",
                Drawers.TriggeringPlayer => $"have that player mill {cards}",
                _ => null,
            };
        }

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            CardsTakenFromLibrary(probe, player, defender: null);

        /// <summary>Reads the public defender bound to a pending attack trigger (CR 508.5).</summary>
        public int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player, Player? defender)
        {
            if (probe.DrawsOnly || player.HasLost) return 0;
            var named = Who switch
            {
                Drawers.You => ReferenceEquals(probe.Controller, player),
                Drawers.Each { Group: DamagedPlayers.Each } => true,
                Drawers.Each => ContextOpponents.AreOpposed(probe.Controller, player),
                Drawers.Target => probe.Targeted.Contains(player),
                Drawers.TriggeringPlayer => ReferenceEquals(probe.TriggeringPlayer, player),
                Drawers.DefendingPlayer => ReferenceEquals(defender, player),
                _ => false,
            };
            if (!named) return 0;
            var requested = HalfLibrary ? HalfUp(player)
                : Count is QuantityDef.Fixed count ? count.Value : Count.Evaluate(probe.Context());
            // CR 701.17b: unlike a draw, a mill only removes the cards the library still holds.
            return Math.Clamp(requested, 0, player.Zones.Library.Count);
        }

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            HalfLibrary ? "EffectDef.Mill.OpponentsHalfLibrary()"
            : Who.SourceIn(writer) is { } who && Count.SourceIn(writer) is { } count
                ? $"new EffectDef.Mill({who}, {count}{(ExplicitYou ? ", ExplicitYou: true" : "")})" : null;

        internal override async ValueTask<ActionResult> ResolveAction(EffectContext context, WhenYouDo? reflexive = null)
        {
            if (Who is not Drawers.You)
                throw new InvalidOperationException("Only a controller's own mill has a single set of result cards.");
            if (context.Controller.HasLost) return default;
            var milled = await MillAction.ApplyAsync(context.Controller, Count.Evaluate(context), context.Resolution)
                .ConfigureAwait(false);
            return new ActionResult(milled.Count, milled);
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            var players = Who is Drawers.You ? context.Controller.HasLost ? [] : new[] { context.Controller }
                : Who.Resolve(context);
            return HalfLibrary ? MillAction.ApplyVariableBatchAsync(players, HalfUp, context.Resolution)
                : MillAction.ApplyAllAsync(players, Count.Evaluate(context), context.Resolution);
        }

        internal int Requested(Player player) => HalfLibrary ? HalfUp(player) : Count.Printed ?? 0;

        private static int HalfUp(Player player) => (player.Zones.Library.Count + 1) / 2;
    }
}
