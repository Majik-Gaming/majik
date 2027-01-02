using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>
    /// "[this spell] deals N damage to target …" / "… to each [group] (and each player)" (CR 120, 608.2c): the resolving
    /// spell or ability deals <see cref="Amount"/> damage to what was chosen for the target slot of
    /// <see cref="Recipient"/>, to the player named by the firing, or to every permanent of its group and every player
    /// <see cref="Players"/> names. The source is normally the resolving object's source (CR 120.7, 609.7).
    /// A target is read after the targets are
    /// rechecked (CR 608.2b), so a slot with no legal pick deals nothing; a group is picked once, as the instruction is
    /// followed (CR 608.2c, 608.2h). Everything is one damage event through the one damage funnel (CR 120.4), whose
    /// replacement step is awaited (CR 614.5, 615, 616), so each recipient's damage is the amount and the recipient the
    /// replacements leave.
    /// </summary>
    public sealed record DealDamage : EffectDef
    {
        /// <summary>CR 615.12. This instruction's damage cannot be prevented.</summary>
        public bool CantBePrevented { get; init; }

        internal override int WatchedDamageTargetValue(object target, in WatchedDamageTargetWorth worth)
        {
            if (target is not Permanent permanent || Amount is not (QuantityDef.TriggeringEventAmount or QuantityDef.Fixed)) return 0;
            var arrives = StandingDamageForecast.Arriving(worth.Game.Self.Replacements, permanent,
                Amount is QuantityDef.Fixed count ? count.Value : worth.Damage, worth.Source);
            return arrives > 0 && TargetedDamageActivationPolicy.Fells(permanent, arrives, CombatAbilities.HasDeathtouch(worth.Source))
                ? worth.ForHarming(permanent, SacrificeTradePolicy.Value(permanent)) : 0;
        }

        internal override bool WantsTopReveal(Game.GameContext game, ICard? source) =>
            GroupDamageWorth.ShapeOf(this) is not { } group
                || source is not null && GroupDamageWorth.ForResolution(group, game, source) > 0;

        internal override int? JoinedTargetSlot => Dealer is null && Recipient is Affected.Target target ? target.Slot : null;

        internal override EffectDef? AtJoinedTarget(int slot) => !Amount.ReadsTargetSlot && Dealer is null && Recipient is Affected.Target target
            ? new DealDamage(target with { Slot = slot }, Amount)
            {
                Players = Players, PrintedSource = PrintedSource, SaysThatAmount = SaysThatAmount,
                TrampleExcessToController = TrampleExcessToController,
                CantBePrevented = CantBePrevented,
            } : null;

        internal override string? CastInstructionOnStack(IReadOnlyList<TargetSpec> targets) =>
            Recipient is Affected.TriggeringPlayer && Dealer is null && Players == DamagedPlayers.None
                && Amount is QuantityDef.Fixed amount ? $"{amount.Value} damage to the spell's caster" : null;

        internal override void ProjectSequenceWorth(ref Players.Agents.SequenceWorth worth) => worth.Add(this);

        internal override void ProjectDepartureWorth(ref DepartureWatchValue worth, in DepartureForecast departure)
        {
            if (Recipient is Affected.TriggeringPermanentController && departure.Leaving.Controller is { } player)
                worth.Lose(player, Majik.Core.Players.Agents.StandingDamageForecast.ToPlayer(player, departure.Source, departure.Amount(Amount)), departure);
        }

        internal override TriggerOffer EventAmountNeeds => Amount.EventAmountOffer;
        internal override int? DamageSentenceSlot => (Recipient as Affected.ControlledByTarget)?.Slot;
        internal override int WatchedDamageLifeCost(Player player, Player controller, Player? namedController,
            Player? namedPlayer, int damage) => Amount is QuantityDef.TriggeringEventAmount
            && (Recipient is Affected.TriggeringPermanentController && player == namedController
                || Recipient is Affected.TriggeringPlayer && player == namedPlayer) ? damage : 0;


        internal override int LifeTakenFromTappedHostsController =>
            Recipient is Affected.TriggeringPermanentController && Amount is QuantityDef.Fixed { Value: var dealt } ? dealt : 0;

        internal override bool HasInstructionValue => FixedOpponentDamage.HasShape(this) || GroupDamageWorth.ShapeOf(this) is not null
            || SweepForecast.NamesAPlayersGroup(this);

        internal override int CoinFlipPositionValue(Game.GameContext game, ICard source) =>
            GroupDamageWorth.ShapeOf(this) is { } group
                ? Math.Max(Majik.Core.Players.Agents.BotPolicies.CoinFlipWorth.LostGame, GroupDamageWorth.ForResolution(group, game, source)) : 0;

        internal override int ControllerLifeThreat =>
            Players == DamagedPlayers.You && Amount is QuantityDef.Fixed amount ? amount.Value : 0;

        internal override int ActivationInstructionValue(Game.GameContext game, ICard source, ActivatedAbility activation,
            Func<Permanent, bool>? givesUp) => GroupDamageWorth.ShapeOf(this) is { } group
                ? GroupDamageWorth.ForActivation(activation, game, group, givesUp)
                : InstructionValue(game, source, givesUp);

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            Amount is QuantityDef.Fixed amount && FixedOpponentDamage.HasShape(this)
                ? OpponentDamageWorth.For(game, source, amount.Value) : 0;

        // The players it also hits are counted beside the permanents, or alone when it reaches none.
        internal override double ModeWorth(Majik.Core.Players.Agents.ModeJudge.View view) =>
            view.Recipients(this) is not { } reached ? view.Players(Players)
                : DescribeRecipientChange() is { Who: Affected.Each } ? reached + view.Players(Players) : reached;

        public DealDamage(Affected Recipient, QuantityDef Amount, Affected? Dealer = null)
        {
            this.Recipient = Recipient is Affected.Target { JoinedSource: null } or Affected.Each
                or Affected.TriggeringPlayer or Affected.ChosenPlayer or Affected.TriggeringPermanentController or Affected.AttackedByIt
                or Affected.TriggeringPermanent or Affected.ControlledByTarget
                ? Recipient
                : throw new ArgumentException("Damage requires an unjoined target, a group, or a player identified by the effect or firing.",
                    nameof(Recipient));
            this.Amount = Amount;
            this.Dealer = Dealer is null or Affected.TriggeringPermanent or Affected.Target { Distributive: false, JoinedSource: null }
                ? Dealer
                : throw new ArgumentException("The explicit dealer must be the triggering permanent or a single target.", nameof(Dealer));
        }

        public DealDamage(DamagedPlayers players, QuantityDef amount)
            : this(players, amount, null) { }

        internal DealDamage(DamagedPlayers players, QuantityDef amount, Affected.TriggeringPermanent? dealer)
        {
            if (players is not (DamagedPlayers.Each or DamagedPlayers.Opponents or DamagedPlayers.OpponentsExceptTriggeringPlayer
                or DamagedPlayers.You or DamagedPlayers.DefendingPlayer))
                throw new ArgumentOutOfRangeException(nameof(players));
            Players = players;
            Amount = amount;
            Dealer = dealer;
        }
        [DefinitionConstructor]
        private static DealDamage FromDefinition(QuantityDef amount, Affected? recipient = null, Affected? dealer = null,
            DamagedPlayers players = DamagedPlayers.None)
        {
            if (recipient is null && players != DamagedPlayers.None)
                return dealer is null or Affected.TriggeringPermanent ? new(players, amount, (Affected.TriggeringPermanent?)dealer)
                    : throw new ArgumentException("Player-only damage requires the triggering permanent as its explicit dealer.", nameof(dealer));
            return new DealDamage(recipient!, amount, dealer) { Players = players };
        }

        // Every creature and each opponent.
        internal override bool HasChapterGame => Players == DamagedPlayers.Opponents && Amount is QuantityDef.Fixed
            && Recipient == new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature)), distributive: true);

        /// <summary>The printed words for the ability's source, for rendering (CR 201.5).</summary>
        public string? PrintedSource { get; init; }

        public bool SaysThatAmount { get; init; }

        /// <summary>The unjoined target slot, group of permanents or recipient named by the firing.</summary>
        public Affected? Recipient { get; }

        /// <summary>The damage to each, evaluated once as the instruction resolves (CR 120.8, 608.2h).</summary>
        public QuantityDef Amount { get; }

        /// <summary>The triggering permanent or the legal target that deals the damage. Null uses the resolving object's
        /// usual source (CR 608.2b, 608.2h).</summary>
        public Affected? Dealer { get; }

        /// <summary>When the explicit dealer has trample, send damage in excess of lethal to the target
        /// creature's controller before either portion is modified (CR 120.4a).</summary>
        internal bool TrampleExcessToController { get; init; }

        /// <summary>"... for each Aura attached to that creature": each permanent is dealt the amount once for each such
        /// permanent attached to it as the damage is dealt (CR 608.2h); one with none is dealt nothing (CR 120.8).</summary>
        public CardSubtype? PerAttached { get; init; }

        /// <summary>What <paramref name="permanent"/> is dealt of <paramref name="amount"/>.</summary>
        internal int AmountTo(Permanent permanent, int amount)
        {
            if (PerAttached is not { } kind) return amount;
            var attached = 0;
            foreach (var other in permanent.Attachments)
                if (CurrentCharacteristics.HasSubtype(other, kind)) attached++;
            return amount * attached;
        }

        /// <summary>The seats that are dealt damage in the same event.</summary>
        public DamagedPlayers Players { get; init; }

        /// <summary>The printed order of the group and the players, where it isn't the usual one.</summary>
        public GroupWording Wording { get; init; }

        public override XGroup? DescribeXGroup() => Recipient is Affected.Each each && Amount == QuantityDef.AnnouncedX
            ? new XGroup(each, XGroupTakes.Damage, Players) : null;

        internal override Targeting.TargetSpec? MustDamage(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Dealer is null && Recipient is Affected.Target && targets is [{ Min: > 0 } aimed] ? aimed : null;

        // CR 603.5: "you may" before damage to a target; the target was chosen before.
        internal override string? OptionalQuestion(IReadOnlyList<TargetSpec> targets)
        {
            // CR 603.5: one question for the whole group, as the ability resolves.
            if (Dealer is null && Recipient is Affected.Each group && Amount is QuantityDef.Fixed { Value: var each })
                return DamageRow.GroupWords(group, this) is { } words
                    ? $"deal {DefinitionLiterals.Number(each)} damage to {words}" : null;
            if (Recipient is not Affected.Target || targets is not [var target]) return null;
            if (Amount is QuantityDef.Fixed { Value: var amount }) return $"deal {DefinitionLiterals.Number(amount)} damage to {target.Description}";
            return Amount is QuantityDef.TriggeringCombatDamage or QuantityDef.TriggeringCastKickerCount ? $"deal that much damage to {target.Description}" : null;
        }

        internal override BotIntent Intent => Recipient is Affected.Each ? BotIntent.Wrath : BotIntent.Burn;

        // After "becomes the target" the event's player is whoever aimed (CR 603.2), on either side.
        internal override Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side)
        {
            // CR 603.3d: a targeted one is aimed by the watcher's controller, so an opponent's is aimed at the asking player's side.
            var atTheAimer = Recipient is Affected.TriggeringPlayer || Recipient is Affected.Target && side < 0;
            return new(false, 0, 0, atTheAimer && Amount is QuantityDef.Fixed damage ? damage.Value : 0);
        }

        // Damage to players is not a change to the group alone, so the bot is not told one that could look one-sided.
        public override RecipientChange? DescribeRecipientChange() => !TrampleExcessToController && PerAttached is null
            && Players == DamagedPlayers.None && Recipient is { } who and not Affected.Each { OfDefendingPlayer: true }
            ? new(who, false, false, (Amount as QuantityDef.Fixed)?.Value, CantBePrevented: CantBePrevented)
            : null;

        // CR 120.8: X = 0 deals no damage, whatever the recipient.
        internal override Func<Game.SpellEmptinessProbe, bool>? WouldChangeSpell => Recipient is Affected.Each group
            ? probe => Amount.AboveZero(probe) && (Players != DamagedPlayers.None
                || group.PicksAny(probe.Caster, probe.X ?? 0, permanent => AmountTo(permanent, 1) > 0))
            : ReadsAnnouncedX ? Amount.AboveZero : null;

        internal override bool IncludesDamage(Func<DealDamage, bool> includes) =>
            Amount is not QuantityDef.Fixed { Value: <= 0 } && includes(this);

        internal override bool ReadsAnnouncedX => Amount == QuantityDef.AnnouncedX;

        internal override IEnumerable<LinkDef> Links => Recipient?.Links ?? [];

        internal override string? SelfWords => PrintedSource ?? Recipient?.SelfWords ?? (Amount as QuantityDef.SourcePower)?.PrintedReference;

        // The enclosing frame writes the targets. Standalone fixed damage families keep their own canonical writer.
        internal override string? SourceIn(DefinitionSourceWriter writer) => SourceIn(writer, allowSeveralTargets: false);

        internal string? SourceIn(DefinitionSourceWriter writer, bool allowSeveralTargets)
        {
            if (TrampleExcessToController) return null;
            if (Dealer is not null)
            {
                if (Recipient is null && Players == DamagedPlayers.Opponents && Amount is QuantityDef.Fixed
                    && PrintedSource is null && Dealer is Affected.TriggeringPermanent
                    && Amount.SourceIn(writer) is { } groupAmount && Dealer.SourceIn(writer) is { } groupDealer)
                    return $"new EffectDef.DealDamage(DamagedPlayers.{Players}, {groupAmount}, {groupDealer})";

                var hasTarget = Recipient is Affected.Target { JoinedSource: null, Distributive: false }
                    && Amount is (QuantityDef.CountOf or QuantityDef.TriggeringCreaturePower or QuantityDef.Fixed);
                var hasController = Recipient is Affected.TriggeringPermanentController
                    && Dealer is Affected.TriggeringPermanent && Amount is QuantityDef.Fixed;
                var attached = Dealer is Affected.TriggeringPermanent && Amount is QuantityDef.TriggeringCombatDamage
                    && PrintedSource == "it" && Recipient is Affected.Target { JoinedSource: null, Distributive: false }
                        or Affected.Each { Filter: TriggeringPlayerPermanentSelector };
                var watchedDamage = Dealer is Affected.TriggeringPermanent && Amount is QuantityDef.TriggeringEventAmount
                    && PrintedSource == "it" && Recipient is Affected.Target { JoinedSource: null, Distributive: false }
                        or Affected.TriggeringPermanentController;
                var namesDealer = attached || watchedDamage;
                return (hasTarget || hasController || namesDealer) && Players == DamagedPlayers.None
                    && (PrintedSource is null || namesDealer) && Recipient?.SourceIn(writer) is { } recipient
                    && Amount.SourceIn(writer) is { } entrantAmount && Dealer.SourceIn(writer) is { } dealer
                    ? $"new EffectDef.DealDamage({recipient}, {entrantAmount}, {dealer})"
                        + (namesDealer ? $" {{ PrintedSource = {writer.Self(PrintedSource!)} }}" : "")
                    : null;
            }

            if (Amount.SourceIn(writer) is not { } amount) return null;
            if (Recipient is Affected.Target { JoinedSource: not null }
                || !allowSeveralTargets && Recipient is Affected.Target { Distributive: true }
                || Recipient is not (null or Affected.Each or Affected.TriggeringPlayer or Affected.ChosenPlayer
                    or Affected.TriggeringPermanentController
                    or Affected.AttackedByIt or Affected.Target or Affected.TriggeringPermanent
                    or Affected.ControlledByTarget)) return null;
            var who = Recipient is null ? $"DamagedPlayers.{Players}" : Recipient.SourceIn(writer);
            if (who is null) return null;
            var members = new List<string>(2);
            if (Recipient is not null && Players != DamagedPlayers.None) members.Add($"Players = DamagedPlayers.{Players}");
            if (Wording != GroupWording.Usual) members.Add($"Wording = GroupWording.{Wording}");
            if (PrintedSource is { } self) members.Add($"PrintedSource = {writer.Self(self)}");
            if (SaysThatAmount) members.Add("SaysThatAmount = true");
            if (PerAttached is { } kind)
                members.Add(writer.Using("Majik.Core.Cards.Types", $"PerAttached = CardSubtype.{kind}"));
            if (CantBePrevented) members.Add("CantBePrevented = true");
            var init = members.Count == 0 ? "" : $" {{ {string.Join(", ", members)} }}";
            return $"new EffectDef.DealDamage({who}, {amount}){init}";
        }

        internal override int? ResolutionTradeValue(EffectContext context) =>
            Dealer is null && Recipient?.Resolve(context) is [Player opponent]
                && ContextOpponents.AreOpposed(context.Controller, opponent)
                    ? SacrificeGain.PlayerDamageWorth(Amount.Evaluate(context), context, opponent)
                    : null;

        public override bool TakesLife() => Players != DamagedPlayers.None
            || Recipient is Affected.Target or Affected.ChosenPlayer or Affected.TriggeringPlayer;

        // CR 120.3a: damage to a player is that much life lost. A player only the firing names is known when the probe
        // supposes one.
        public override int LifeChange(LibraryTakeProbe probe, Player player)
        {
            var own = ReferenceEquals(player, probe.Controller);
            var named = Recipient is Affected.Target && probe.Targeted.Contains(player)
                || Recipient is Affected.TriggeringPlayer && ReferenceEquals(player, probe.TriggeringPlayer);
            var grouped = Players switch
            {
                DamagedPlayers.Each => true,
                DamagedPlayers.You => own,
                DamagedPlayers.Opponents => ContextOpponents.AreOpposed(probe.Controller, player),
                DamagedPlayers.OpponentsExceptTriggeringPlayer => probe.TriggeringPlayer is { } hit
                    && hit.Id != player.Id && ContextOpponents.AreOpposed(probe.Controller, player),
                _ => false,
            };
            var times = (named ? 1 : 0) + (grouped ? 1 : 0);
            if (times == 0) return 0;
            var amount = Amount is QuantityDef.TriggeringCombatDamage ? Math.Max(0, probe.TriggeringAmount ?? 0)
                : LifeAmount(probe, Amount);
            return -times * amount;
        }

        internal override ValueTask Resolve(EffectContext context) => Resolve(context, Amount.Evaluate(context));

        internal async ValueTask Resolve(EffectContext context, int amount)
        {
            if (amount <= 0) return;
            var damage = new List<DamageToDeal>();
            Collect(context, amount, damage);
            if (damage.Count == 0) return;
            // CR 616.1, 800.4a. An order choice can remove a recipient or the resolving spell or ability.
            await DamageFunnel.DealTogetherAsync(damage, context.Resolution,
                validity: DamageValidity.ForResolution(context.Resolution)).ConfigureAwait(false);
        }

        internal void Collect(EffectContext context, int amount, List<DamageToDeal> damage)
        {
            if (amount <= 0) return;
            var dealer = Dealer?.NamedObject(context) ?? default;
            if (Dealer is not null && dealer.Card is null) return;
            if (Recipient is not null)
            {
                foreach (var recipient in Recipient.Resolve(context))
                {
                    var dealt = recipient is Permanent hit ? AmountTo(hit, amount) : amount;
                    if (dealt <= 0) continue;
                    if (TrampleExcessToController && dealer.Card is Permanent source
                        && recipient is Permanent { Controller: { } controller } creature
                        && creature.IsEffectivelyCreature() && CombatAbilities.HasTrample(source))
                    {
                        // CR 120.4a: greatest excess across current types means the least applicable threshold.
                        var threshold = CombatDamageAssignment.Lethal(source, creature);
                        if (CurrentCharacteristics.HasType(creature, CardType.Planeswalker))
                            threshold = Math.Min(threshold, creature.Counters.Count(CounterType.Loyalty));
                        if (creature.IsBattle)
                            threshold = Math.Min(threshold, creature.Counters.Count(CounterType.Defense));
                        var toCreature = Math.Min(dealt, threshold);
                        if (toCreature > 0) damage.Add(new(creature, toCreature, source, dealer.Object));
                        if (toCreature < dealt) damage.Add(new(controller, dealt - toCreature, source, dealer.Object));
                    }
                    else
                        damage.Add(new(recipient, dealt, dealer.Card, dealer.Object) { CantBePrevented = CantBePrevented });
                }
            }
            // CR 109.5, 508.5: one named player, who is dealt nothing once they have left the game (CR 800.4a).
            if (Players is DamagedPlayers.You or DamagedPlayers.DefendingPlayer
                && (Players == DamagedPlayers.You ? context.Controller : context.Resolution.DefendingPlayer) is { HasLost: false } named)
                damage.Add(new(named, amount, dealer.Card, dealer.Object) { CantBePrevented = CantBePrevented });
            var excludedPlayer = context.Resolution.TriggeringPlayer;
            if (Players is DamagedPlayers.Each or DamagedPlayers.Opponents or DamagedPlayers.OpponentsExceptTriggeringPlayer
                && (Players != DamagedPlayers.OpponentsExceptTriggeringPlayer || excludedPlayer is not null))
            {
                var seats = ApnapOrdering.PlayersThisTurn([.. context.Scope.Players]);
                var players = Players == DamagedPlayers.Each
                    ? seats.Where(player => !player.HasLost)
                    : ContextOpponents.Of(seats, context.Controller);
                foreach (var player in players)
                {
                    if (Players == DamagedPlayers.OpponentsExceptTriggeringPlayer
                        && player.Id == excludedPlayer?.Id) continue;
                    damage.Add(new(player, amount, dealer.Card, dealer.Object) { CantBePrevented = CantBePrevented });
                }
            }
        }
    }
}
