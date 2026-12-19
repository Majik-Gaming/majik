using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Services;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>
    /// "[this spell] deals N damage to target …" / "… to each [group] (and each player)" (CR 120, 608.2c): the resolving
    /// spell or ability deals <paramref name="Amount"/> damage to what was chosen for the target slot of
    /// <paramref name="Recipient"/>, to the player named by the firing, or to every permanent of its group and every player
    /// <see cref="Players"/> names. The source is normally the resolving object's source (CR 120.7, 609.7).
    /// A target is read after the targets are
    /// rechecked (CR 608.2b), so a slot with no legal pick deals nothing; a group is picked once, as the instruction is
    /// followed (CR 608.2c, 608.2h). Everything is one damage event through the one damage funnel (CR 120.4), whose
    /// replacement step is awaited (CR 614.5, 615, 616), so each recipient's damage is the amount and the recipient the
    /// replacements leave.
    /// </summary>
    /// <param name="Recipient">The slot of the target with no source joined, the group, or the player named by the firing.</param>
    /// <param name="Amount">The damage to each, evaluated once as the instruction resolves; none or less deals nothing
    /// (CR 120.8).</param>
    /// <param name="Dealer">The permanent named by the trigger, with its last-known information if it left (CR 608.2h),
    /// or null for the usual source of the resolving spell or ability. This does not change which object targets.</param>
    public sealed record DealDamage(Affected Recipient, QuantityDef Amount, Affected? Dealer = null) : EffectDef
    {
        /// <summary>The recipient of the damage.</summary>
        public Affected Recipient { get; } = Recipient is Affected.Target { JoinedSource: null } or Affected.Each or Affected.TriggeringPlayer
            ? Recipient
            : throw new ArgumentException("Damage requires an unjoined target, a group, or a player named by the firing.",
                nameof(Recipient));

        /// <summary>The printed words for the ability's source, for rendering (CR 201.5).</summary>
        public string? PrintedSource { get; init; }

        public Affected? Dealer { get; } = Dealer is null or Affected.TriggeringPermanent ? Dealer
            : throw new ArgumentException("The explicit dealer must be the triggering permanent.", nameof(Dealer));

        /// <summary>The players the group's damage is dealt to as well; none for damage to a target.</summary>
        public DamagedPlayers Players { get; init; }

        internal override BotIntent Intent => Recipient is Affected.Each ? BotIntent.Wrath : BotIntent.Burn;

        // Damage to players is not a change to the group alone, so the bot is not told one that could look one-sided.
        public override RecipientChange? DescribeRecipientChange() => Players == DamagedPlayers.None
            ? new(Recipient, false, false, (Amount as QuantityDef.Fixed)?.Value)
            : null;

        internal override Func<Game.SpellEmptinessProbe, bool>? WouldChangeSpell => Recipient is Affected.Each group
            ? probe => Amount.AboveZero(probe) && (Players != DamagedPlayers.None || group.PicksAny(probe.Caster, probe.X ?? 0))
            : null;

        internal override bool ReadsAnnouncedX => Amount == QuantityDef.AnnouncedX;

        internal override IEnumerable<LinkDef> Links => Recipient.Links;

        internal override string? SelfWords => PrintedSource ?? Recipient.SelfWords;

        // A target's damage is written by the family that reads its line, with the line's target phrase.
        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Dealer is not null)
                return Recipient is Affected.Target { JoinedSource: null, Distributive: false } && Players == DamagedPlayers.None
                    && PrintedSource is null && Recipient.SourceIn(writer) is { } target && Amount is QuantityDef.CountOf
                    && Amount.SourceIn(writer) is { } counted && Dealer.SourceIn(writer) is { } dealer
                    ? $"new EffectDef.DealDamage({target}, {counted}, {dealer})"
                    : null;

            if (Recipient is not (Affected.Each or Affected.TriggeringPlayer)
                || Recipient.SourceIn(writer) is not { } who
                || Amount.SourceIn(writer) is not { } amount) return null;
            var members = new List<string>(2);
            if (Players != DamagedPlayers.None) members.Add($"Players = DamagedPlayers.{Players}");
            if (PrintedSource is { } self) members.Add($"PrintedSource = {writer.Self(self)}");
            var init = members.Count == 0 ? "" : $" {{ {string.Join(", ", members)} }}";
            return $"new EffectDef.DealDamage({who}, {amount}){init}";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var amount = Amount.Evaluate(context);
            if (amount <= 0) return;
            var dealer = Dealer is null ? null : context.Resolution.TriggeringObject;
            if (Dealer is not null && dealer is null) return;
            // CR 120.4 — every recipient is dealt its damage at once, in one call.
            var damage = new List<DamageToDeal>();
            foreach (var recipient in Recipient.Resolve(context)) damage.Add(new(recipient, amount, dealer?.Card, dealer?.Object));
            if (Players != DamagedPlayers.None)
                foreach (var player in ApnapOrdering.PlayersThisTurn([.. context.Scope.Players]))
                    if (!player.HasLost && (Players == DamagedPlayers.Each || !ReferenceEquals(player, context.Controller)))
                        damage.Add(new(player, amount, dealer?.Card, dealer?.Object));
            if (damage.Count == 0) return;
            await DamageFunnel.DealTogetherAsync(damage, context.Resolution).ConfigureAwait(false);
        }
    }
}
