using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Players;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Target player draws two cards", "each player draws X cards" (CR 121.2c): every number is fixed
    /// before anybody draws (CR 107.3, 608.2h): the count reads "you" as the resolving object's controller (CR 109.5) and "that
    /// player" as the one drawing. Then each named player in turn order
    /// makes all of their draws before the next player starts, through the one draw path, which replaces the number and each
    /// draw for that player (CR 121.2a, 121.6b). State-based actions wait for the instruction's end (CR 704.3), so an empty
    /// library loses only then (CR 704.5b).
    /// <para><paramref name="CountedByDrawer"/> is for a count the card words for the player drawing ("in their graveyard",
    /// "they control"): it is read with that player as "you", once for each of them.</para>
    /// <para><paramref name="Additional"/> preserves the printed wording. The ability makes its own draw,
    /// separate from the turn's draw (CR 504.1–2).</para></summary>
    public sealed record PlayersDraw(Drawers Who, QuantityDef Count, bool CountedByDrawer = false,
        bool Additional = false, bool MayDraw = false) : EffectDef
    {
        internal override EffectDef? AtJoinedTarget(int slot) => Count.ReadsTargetSlot ? null : AboutTargetPlayer(slot);

        internal override Drawers? JoinedPlayerSubject => Who;

        internal override int? TargetPlayerSlot => Who is Drawers.Target target ? target.Slot : null;

        internal override int WatchedDamageTargetValue(object target, in WatchedDamageTargetWorth worth) =>
            Who is Drawers.Target && Count is QuantityDef.Fixed count && target is Player drawer
                ? CombatHitValue.DrawWorth(worth.Game.Self, drawer, count.Value, worth.Optional) : 0;

        internal override EffectDef? AboutTargetPlayer(int slot) => Who is Drawers.Target ? this with { Who = new Drawers.Target(slot) } : null;

        internal override void ProjectSequenceWorth(ref Players.Agents.SequenceWorth worth) => worth.Add(this);

        internal override void ProjectDepartureWorth(ref DepartureWatchValue worth, in DepartureForecast departure) =>
            worth.Draw(Who switch
            {
                Drawers.ObjectController => departure.Leaving.Controller,
                Drawers.You => departure.Watcher,
                _ => null,
            }, departure.Amount(Count), departure.Optional || MayDraw);

        internal override Payments.PaymentPreference? PaymentWish => Count.PaymentWish;

        internal override TriggerOffer EventAmountNeeds => Count.EventAmountOffer;

        internal override BotIntent Intent => BotIntent.Draw;

        internal override int AttackInstructionValue(in AttackInstructionWorth worth)
        {
            if (Count is not QuantityDef.Fixed count || worth.Recipient(Who) is not { } recipient) return 0;
            return CombatHitValue.DrawWorth(worth.Actor, recipient, count.Value, MayDraw || worth.Optional);
        }

        internal override bool ReadsAnnouncedX => Count == QuantityDef.AnnouncedX;

        public override bool DrawsAnnouncedX() => ReadsAnnouncedX;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player)
        {
            var context = probe.Context();
            if (!Who.Resolve(context).Contains(player)) return 0;
            return Math.Max(0, Count.Evaluate(
                (CountedByDrawer ? context.ForTargetlessPlayer(player) : context).WithChosenPlayer(player)));
        }

        public override int HandOfTargetAfter(int cards) =>
            Who is Drawers.Target && Count is QuantityDef.Fixed count ? cards + count.Value : cards;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who && Count.SourceIn(writer) is { } count
                ? $"new EffectDef.PlayersDraw({who}, {count}{(CountedByDrawer ? ", CountedByDrawer: true" : "")}{(Additional ? ", Additional: true" : "")}{(MayDraw ? ", MayDraw: true" : "")})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var players = Who.Resolve(context);
            if (players.Count == 0) return;
            // CR 608.2h — every number is fixed before anyone draws; each may be that player's own.
            var counts = new int[players.Count];
            for (var i = 0; i < counts.Length; i++) counts[i] = Count.Evaluate(
                (CountedByDrawer ? context.ForTargetlessPlayer(players[i]) : context).WithChosenPlayer(players[i]));
            var resolution = context.Resolution;
            for (var i = 0; i < counts.Length; i++)
            {
                var player = players[i];
                var count = counts[i];
                if (count <= 0 || player.HasLost) continue;

                // CR 603.5, 608.2h, 800.4a: the player who would draw decides during resolution.
                if (MayDraw)
                {
                    if (!Fx.MayChooseToDraw(player, count)) continue;
                    var choice = new YesNo(player, new DecisionContext(DecisionReason.May, $"Draw {DrawnCards.Words(QuantityDef.Of(count))}?")
                    {
                        View = resolution.Game?.AsSeenBy(player),
                        Source = context.SourceCard,
                        Intent = PairedDrawPolicy.Expected(player, count) <= player.Zones.Library.Count
                            || player.Replacements?.SavesFromEmptyLibrary(player) == true ? Intent : BotIntent.NoBenefit,
                    });
                    if (!await resolution.Decisions.Ask(choice, resolution.Ct).ConfigureAwait(false)) continue;
                }
                await Fx.DrawCardsAsync(player, count, resolution).ConfigureAwait(false);
            }
        }
    }
}
