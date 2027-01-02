using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;

namespace Majik.Core.Definitions;

/// <summary>Whose life a life loss instruction names (CR 109.5, 115.1, 102.2).</summary>
public enum LifeLosers
{
    You,
    EachOpponent,
    Target,

    /// <summary>"That player", "they": the player the event of the trigger names (CR 603.2).</summary>
    ThatPlayer,
    EachPlayer,
    DefendingPlayer,
    ItsController,
    ThatCreaturesController,
}

public abstract partial record EffectDef
{
    /// <summary>"You lose 2 life", "each opponent loses 1 life", "target player loses 3 life", "that player loses 1 life"
    /// (CR 119.3): each named player
    /// loses the evaluated amount, one who has left the game nothing (CR 800.4a), in turn order from the active player (CR 101.4). Life
    /// loss is not damage (CR 120.3), and state-based actions wait for the whole spell or ability (CR 704.3).</summary>
    public sealed record LoseLife : EffectDef, IUnpaidArm
    {
        // CR 603.2: after "becomes the target" the named player is whoever aimed, and "you" is the watcher's controller.
        internal override Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side) =>
            Amount is not QuantityDef.Fixed { Value: var taken } ? default : Who switch
            {
                LifeLosers.ThatPlayer => new(false, 0, 0, taken),
                LifeLosers.You => side > 0 ? new(false, 0, 0, taken) : new(false, 0, 1, 0),
                _ => default,
            };

        internal override int? TargetPlayerSlot => Who == LifeLosers.Target ? Slot : null;
        internal override QuantityDef LifeQuantity => Amount;
        internal override TriggerOffer LifeRecipientNeeds => Who switch
        {
            LifeLosers.ThatPlayer => TriggerOffer.Player,
            LifeLosers.ItsController or LifeLosers.ThatCreaturesController => TriggerOffer.ObjectController,
            _ => TriggerOffer.None,
        };

        internal override EffectDef WithFixedLifeQuantity(int value) => new LoseLife(LifeLosers.You, QuantityDef.Of(value));

        internal override int LifeTakenFromTappedHostsController =>
            Who is LifeLosers.ItsController or LifeLosers.ThatCreaturesController && Amount is QuantityDef.Fixed { Value: var lost } ? lost : 0;

        internal override string? RevealedLifeWords() => Amount is QuantityDef.RevealedTopMaxManaValue ? Who switch
        {
            LifeLosers.You => "You lose life",
            LifeLosers.EachOpponent => "Each opponent loses life",
            _ => null,
        } : null;

        internal override EffectDef? AboutTargetPlayer(int slot) =>
            Who == LifeLosers.Target ? new LoseLife(LifeLosers.Target, Amount, slot) : null;

        internal override void ProjectSequenceWorth(ref Players.Agents.SequenceWorth worth) => worth.Add(this);

        internal override void ProjectDepartureWorth(ref DepartureWatchValue worth, in DepartureForecast departure) =>
            worth.Lose(Who switch
            {
                LifeLosers.ItsController or LifeLosers.ThatCreaturesController => departure.Leaving.Controller,
                LifeLosers.ThatPlayer => departure.NamedPlayer,
                LifeLosers.You => departure.Watcher,
                _ => null,
            }, departure.Amount(Amount), departure);

        internal override TriggerOffer EventAmountNeeds => Amount.EventAmountOffer;
        internal override int WatchedDamageLifeCost(Player player, Player controller, Player? namedController,
            Player? namedPlayer, int damage) => Amount is QuantityDef.TriggeringEventAmount
            && Who is LifeLosers.ItsController or LifeLosers.ThatCreaturesController && player == namedController ? damage : 0;


        internal override bool HasInstructionValue => Amount.CanReadForPlayer;

        internal override int ControllerLifeThreat =>
            Who == LifeLosers.You && Amount is QuantityDef.Fixed amount ? amount.Value : 0;

        internal override double ModeWorth(Players.Agents.ModeJudge.View view) =>
            this is { Who: LifeLosers.EachOpponent, Amount: QuantityDef.Fixed lost } ? view.OpponentsLose(lost.Value) : base.ModeWorth(view);

        internal override int? InstructionTargetValue(Game.GameContext game, object candidate) =>
            Who == LifeLosers.Target && candidate is Player player && AmountForecast.For(Amount, game.Self) is { } amount
                ? LifeLossWorth.For(game.Self, player, Math.Max(0, amount)) : null;

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            Amount is QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.RecipientsLifeLost } && Who == LifeLosers.EachOpponent
                ? ContextOpponents.Of(game.AllPlayers, game.Self).Sum(player => LifeLossWorth.For(game.Self, player, player.LifeLostThisTurn))
                : AmountForecast.For(Amount, game.Self, source as Card, source as Permanent) is { } amount ? Who switch
            {
                LifeLosers.EachOpponent => LifeLossWorth.ForOpponents(game, Math.Max(0, amount)),
                LifeLosers.EachPlayer => LifeLossWorth.ForEveryone(game, Math.Max(0, amount)),
                _ => 0,
            } : 0;

        bool IUnpaidArm.DescribesUnpaidCost => Who == LifeLosers.You && !They;

        Players.Agents.PaymentOffer? IUnpaidArm.OfferToAvoid(Players.Player payer, ValueObjects.ManaCost mana,
            IReadOnlyList<Costs.ICost>? other, EffectContext context) =>
            Who == LifeLosers.You && !They ? Players.Agents.PaymentOffer.LoseLifeUnless(payer, mana,
                Amount.Evaluate(context), context.SourceCard, other) : null;

        public LoseLife(LifeLosers Who, QuantityDef Amount, int Slot = 0, bool They = false)
        {
            if (!Enum.IsDefined(Who))
                throw new ArgumentOutOfRangeException(nameof(Who), Who, "Who loses life.");
            this.Who = Who;
            this.Amount = Amount ?? throw new ArgumentNullException(nameof(Amount));
            this.Slot = Slot == 0 || Slot > 0 && Who == LifeLosers.Target
                ? Slot
                : throw new ArgumentOutOfRangeException(nameof(Slot), Slot, "Only a target has a slot.");
            this.They = !They || Who == LifeLosers.ThatPlayer
                ? They
                : throw new ArgumentOutOfRangeException(nameof(They), They, "Only the event's player is \"they\".");
        }

        public LifeLosers Who { get; }

        /// <summary>The life each loses, evaluated once as the instruction resolves (CR 608.2h).</summary>
        public QuantityDef Amount { get; }

        /// <summary>The target slot, for <see cref="LifeLosers.Target"/>.</summary>
        public int Slot { get; }

        /// <summary>The card says "they lose" for "that player loses".</summary>
        public bool They { get; }

        internal override BotIntent Intent => Who == LifeLosers.You ? BotIntent.None : BotIntent.Burn;

        internal override bool IsOnlyARider => Who == LifeLosers.You;

        public override RecipientChange? DescribeRecipientChange() => Who == LifeLosers.Target
            ? new(new Affected.Target(Slot), Helps: false, Temporary: false)
            : null;

        internal override bool ReadsAnnouncedX => Amount.XMultiplier is not null and not 0;

        internal override QuantityDef? PlayerAmount => Who is LifeLosers.You or LifeLosers.EachOpponent ? Amount : null;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Amount.SourceIn(writer) is not { } amount ? null
                : Who == LifeLosers.Target && Slot != 0
                    ? $"new EffectDef.LoseLife(LifeLosers.Target, {amount}, {DefinitionLiterals.Number(Slot)})"
                    : $"new EffectDef.LoseLife(LifeLosers.{Who}, {amount}{(They ? ", They: true" : "")})";

        public override bool TakesLife() => true;

        public override int LifeChange(LibraryTakeProbe probe, Player player)
        {
            var named = Who switch
            {
                LifeLosers.You => ReferenceEquals(player, probe.Controller),
                LifeLosers.EachPlayer => !player.HasLost,
                LifeLosers.EachOpponent => ContextOpponents.AreOpposed(probe.Controller, player),
                LifeLosers.Target => probe.Targeted.Contains(player),
                // Nobody, unless the probe supposes a firing.
                LifeLosers.ThatPlayer => ReferenceEquals(player, probe.TriggeringPlayer),
                _ => false,
            };
            if (!named) return 0;
            var amount = Amount is QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.RecipientsLifeLost }
                ? player.LifeLostThisTurn : LifeAmount(probe, Amount);
            return Who == LifeLosers.EachPlayer && player.Replacements?.Prohibits(new Effects.LifeLossIntent(player, amount)) == true
                ? 0 : -amount;
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            ResolveLoss(context, measureLoss: false);
            return ValueTask.CompletedTask;
        }

        internal override InstructionResultKind? ProducedResult => InstructionResultKind.LifeLost;

        internal override ValueTask<InstructionResult> ResolveRecording(EffectContext context) =>
            ValueTask.FromResult(new InstructionResult(InstructionResultKind.LifeLost, ResolveLoss(context, measureLoss: true)));

        private int ResolveLoss(EffectContext context, bool measureLoss)
        {
            if (Who == LifeLosers.EachPlayer && Amount is QuantityDef.RevealedTopMaxManaValue { ForController: true })
            {
                var revealed = context.RevealedTopCards;
                var players = ApnapOrdering.PlayersThisTurn([.. context.Scope.Players])
                    .Where(player => revealed.Any(card => card.PlayerId == player.Id)).ToArray();
                return Fx.ChangeLifeTogether(context.Controller, players, 0,
                    player => -revealed.First(card => card.PlayerId == player.Id).ManaValue, measureLoss);
            }
            if (Who == LifeLosers.EachOpponent && Amount is QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.RecipientsLifeLost })
            {
                var opponents = ContextOpponents.Of(ApnapOrdering.PlayersThisTurn([.. context.Scope.Players]), context.Controller).ToArray();
                return Fx.ChangeLifeTogether(context.Controller, opponents, 0, opponent => -opponent.LifeLostThisTurn, measureLoss);
            }
            var amount = Amount.Evaluate(context);
            if (amount <= 0) return 0;
            if (Who is LifeLosers.EachPlayer or LifeLosers.EachOpponent)
            {
                var seats = ApnapOrdering.PlayersThisTurn([.. context.Scope.Players]);
                var recipients = Who == LifeLosers.EachPlayer ? seats : ContextOpponents.Of(seats, context.Controller).ToArray();
                return Fx.ChangeLifeTogether(context.Controller, recipients, -amount, measureLoss: measureLoss);
            }
            // One instruction: durations are judged when every named player has lost the life (CR 611.2b).
            using var change = Fx.ChangeTogether(context.Controller);
            var lost = 0;
            void Lose(Player player)
            {
                if (measureLoss) lost += Fx.LoseLifeWithResult(player, amount);
                else Fx.LoseLife(player, amount);
            }

            if (Who == LifeLosers.You) Lose(context.Controller);
            else if (Who is LifeLosers.DefendingPlayer or LifeLosers.ItsController or LifeLosers.ThatCreaturesController)
            {
                var player = Who == LifeLosers.DefendingPlayer ? context.Resolution.DefendingPlayer
                    : context.Resolution.TriggeringObjectController;
                if (player is { HasLost: false }) Lose(player);
            }
            else if (Who == LifeLosers.ThatPlayer)
            {
                // CR 800.4a: one who has left loses nothing.
                if (context.Resolution.TriggeringPlayer is { HasLost: false } named) Lose(named);
            }
            else if (Who == LifeLosers.Target)
                foreach (var target in context.Targets(Slot))
                {
                    if (target is Player player) Lose(player);
                }
            return lost;
        }
    }
}
