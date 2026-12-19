using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Services;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>
    /// "[this spell] deals N damage to target …" / "… to each [group] (and each player)" (CR 120, 608.2c): the resolving
    /// spell or ability deals <see cref="Amount"/> damage to the target slot or group of permanents in
    /// <see cref="Recipient"/> and the seats named by <see cref="Players"/>. The source is normally the resolving
    /// object's source (CR 120.7, 609.7). A target is read after the targets are
    /// rechecked (CR 608.2b), so a slot with no legal pick deals nothing; a group is picked once, as the instruction is
    /// followed (CR 608.2c, 608.2h). Everything is one damage event through the one damage funnel (CR 120.4), whose
    /// replacement step is awaited (CR 614.5, 615, 616), so each recipient's damage is the amount and the recipient the
    /// replacements leave.
    /// </summary>
    public sealed record DealDamage : EffectDef
    {
        public DealDamage(Affected Recipient, QuantityDef Amount, Affected? Dealer = null)
        {
            this.Recipient = Recipient is Affected.Target { JoinedSource: null } or Affected.Each
                ? Recipient
                : throw new ArgumentException("Damage goes to a target, with no source joined to it, or to a group.",
                    nameof(Recipient));
            this.Amount = Amount;
            this.Dealer = Dealer is null or Affected.TriggeringPermanent ? Dealer
                : throw new ArgumentException("The explicit dealer must be the triggering permanent.", nameof(Dealer));
        }

        public DealDamage(DamagedPlayers players, QuantityDef amount)
        {
            if (players is not (DamagedPlayers.Each or DamagedPlayers.Opponents))
                throw new ArgumentOutOfRangeException(nameof(players));
            Players = players;
            Amount = amount;
        }

        /// <summary>The target slot or group of permanents, if the instruction names either.</summary>
        public Affected? Recipient { get; }

        /// <summary>The damage to each, evaluated once as the instruction resolves (CR 120.8, 608.2h).</summary>
        public QuantityDef Amount { get; }

        /// <summary>The triggering permanent, or null for the resolving object's usual source (CR 608.2h).</summary>
        public Affected? Dealer { get; }

        /// <summary>The seats that are dealt damage in the same event.</summary>
        public DamagedPlayers Players { get; init; }

        internal override BotIntent Intent => Recipient is Affected.Each ? BotIntent.Wrath : BotIntent.Burn;

        // Damage to players is not a change to the group alone, so the bot is not told one that could look one-sided.
        public override RecipientChange? DescribeRecipientChange() => Players == DamagedPlayers.None && Recipient is { } who
            ? new(who, false, false, (Amount as QuantityDef.Fixed)?.Value)
            : null;

        internal override Func<Game.SpellEmptinessProbe, bool>? WouldChangeSpell => Recipient is Affected.Each group
            ? probe => Amount.AboveZero(probe) && (Players != DamagedPlayers.None || group.PicksAny(probe.Caster, probe.X ?? 0))
            : null;

        internal override bool ReadsAnnouncedX => Amount == QuantityDef.AnnouncedX;

        internal override IEnumerable<LinkDef> Links => Recipient?.Links ?? [];

        internal override string? SelfWords => Recipient?.SelfWords ?? (Amount as QuantityDef.SourcePower)?.PrintedReference;

        // A target's damage is written by the family that reads its line, with the line's target phrase.
        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Dealer is not null || Amount.SourceIn(writer) is not { } amount) return null;
            if (Recipient is null) return $"new EffectDef.DealDamage(DamagedPlayers.{Players}, {amount})";
            if (Recipient is not Affected.Each group || group.SourceIn(writer) is not { } who) return null;
            var players = Players == DamagedPlayers.None ? "" : $" {{ Players = DamagedPlayers.{Players} }}";
            return $"new EffectDef.DealDamage({who}, {amount}){players}";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var amount = Amount.Evaluate(context);
            if (amount <= 0) return;
            var dealer = Dealer is null ? null : context.Resolution.TriggeringObject;
            if (Dealer is not null && dealer is null) return;
            // CR 120.4 — every recipient is dealt its damage at once, in one call.
            var damage = new List<DamageToDeal>();
            if (Recipient is not null)
                foreach (var recipient in Recipient.Resolve(context)) damage.Add(new(recipient, amount, dealer?.Card, dealer?.Object));
            if (Players != DamagedPlayers.None)
            {
                var seats = ApnapOrdering.PlayersThisTurn([.. context.Scope.Players]);
                var players = Players == DamagedPlayers.Opponents
                    ? ContextOpponents.Of(seats, context.Controller)
                    : seats.Where(player => !player.HasLost);
                foreach (var player in players) damage.Add(new(player, amount, dealer?.Card, dealer?.Object));
            }
            if (damage.Count == 0) return;
            await DamageFunnel.DealTogetherAsync(damage, context.Resolution).ConfigureAwait(false);
        }
    }
}
