using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Tokens;

using Majik.Core.Cards;
using Majik.Core.Players.Agents;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>
    /// "Create [a number of] [tapped] [predefined] token(s)", or "investigate" (CR 111.10, 701.7a, 701.16a): the ability's
    /// controller or a named target player creates them through <see cref="CreatePredefinedTokenEffect"/>, as one creation a
    /// token doubler replaces (CR 614.1a, 614.16). It names the token and adds nothing: what the token is and does is the rule
    /// of <see cref="PredefinedToken"/>, the same for every card. A Role is created attached to a creature, so it is another
    /// node's (CR 111.10j to 111.10r).
    /// </summary>
    /// <param name="Count">How many; the number is read where the ability resolves (CR 608.2h).</param>
    /// <param name="Token">The predefined token, no Role.</param>
    /// <param name="Tapped">Whether they are created tapped.</param>
    /// <param name="Investigate">The instruction is "investigate": each is a Clue created by investigating (CR 701.16a), which
    /// "whenever you investigate" sees. Only a Clue is, and it is never tapped.</param>
    public sealed record CreatePredefinedTokens(
        QuantityDef Count, PredefinedToken Token, bool Tapped = false, bool Investigate = false) : EffectDef
    {
        internal override bool IsTargetPlayerTokenInstruction => HasTargetPlayerCreator && Creator is { Slot: 0 }
            && !Tapped && Count is QuantityDef.Fixed { Value: >= 1 and <= 10 };

        internal override void ProjectSequenceWorth(ref Players.Agents.SequenceWorth worth) => worth.Add(this);

        internal override void ProjectDepartureWorth(ref DepartureWatchValue worth, in DepartureForecast departure) =>
            worth.Benefit(departure.Watcher, 2);

        internal override string? RenderParleyReward(IRenderer renderer) => Investigate ? "you investigate"
            : ParleyRow.TokenWords(this with { Count = QuantityDef.Of(1) }, renderer);

        internal override int AttackInstructionValue(in AttackInstructionWorth worth) =>
            Creator is null && Count is QuantityDef.Fixed { Value: > 0 } count
                ? worth.ForController(PredefinedTokensWorth.Of(Token, count.Value, worth.Controller.Zones.Library.Count, givesUp: null)) : 0;

        internal override Cards.BotIntent Intent =>
            Creator is null ? base.Intent : base.Intent | Cards.BotIntent.BenefitsTarget;

        internal override double ModeWorth(Players.Agents.ModeJudge.View view) => Creator is null
            ? Count is QuantityDef.X ? view.TokenCount(Count)
                : IsVariableTokenBatch ? view.CountedPredefinedTokens(this) : 1
            : (view.Recipients(this) ?? 0) * (Count is QuantityDef.Fixed amount ? amount.Value : 1);

        internal override int? ResolutionSacrificeValue(EffectContext context, Permanent fodder) =>
            Creator is null ? Count.Evaluate(context) * CreatureSacrificeActivationPolicy.PointsPerCard : null;

        public override RecipientChange? DescribeRecipientChange() => Creator is { } target
            ? new(target, Helps: true, Temporary: false) : null;

        internal override TokenCreationPart? CreationPart(Func<QuantityDef, int> evaluate)
        {
            var count = evaluate(Count);
            return count > 0 ? new(TokenFactory.PredefinedSpec(Token), count, Tapped) : null;
        }

        internal override string? CastInstructionOnStack(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Creator is null && Count is QuantityDef.Fixed { Value: 1 } ? OptionalQuestion(targets) : null;

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Investigate && targets.Count == 0 ? "investigate" : null;

        internal override bool HasInstructionValue =>
            Creator is null && (Count is QuantityDef.Fixed || IsVariableTokenBatch && Count is not QuantityDef.X);
        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            !HasInstructionValue ? 0 : Count is QuantityDef.Fixed fixedCount
                ? PredefinedTokensWorth.Of(Token, fixedCount.Value, game.Self.Zones.Library.Count, givesUp)
                : PredefinedTokensWorth.Counted(this, game.Self, source, givesUp);

        internal override int ActivationInstructionValue(Game.GameContext game, ICard source, ActivatedAbility activation,
            Func<Permanent, bool>? givesUp) =>
            PredefinedTokensWorth.CanTap(activation, game) ? InstructionValue(game, source, givesUp) : 0;

        internal override bool ReadsAnnouncedX => Count is QuantityDef.X;

        internal override bool IsVariableTokenBatch => Creator is null && !Investigate && TokenBatchCount.IsVariable(Count);

        internal override QuantityDef? TargetTokenQuantity => Count.ReadsTargetSlot ? Count : null;

        internal override EffectDef WithResolvedTokenCount(int value) => this with { Count = QuantityDef.Of(value) };

        internal override double ProjectTokenBatch(Players.Player creator, int value, Cards.Permanent? leaving) =>
            Players.Agents.PredefinedTokensWorth.AfterReplacements(this, creator, value,
                leaving is null ? null : permanent => ReferenceEquals(permanent, leaving));

        internal override bool OnlyMakesAnnouncedTokens => Count is QuantityDef.X;

        internal override Func<Game.SpellEmptinessProbe, bool>? WouldChangeSpell =>
            Count is QuantityDef.X ? Count.AboveZero : IsVariableTokenBatch
                ? probe => AmountForecast.TokenBatchMightMakeTokens(Count, probe) : null;

        internal override TriggerOffer EventAmountNeeds => Count.EventAmountOffer is var offer && offer != TriggerOffer.None
            ? TriggerOffer.NewToken | offer : TriggerOffer.None;

        public PredefinedToken Token { get; } = Check(Token, Tapped, Investigate);
        public bool Tapped { get; } = Tapped;
        public bool Investigate { get; } = Investigate;

        /// <summary>The instruction spells out its controller as "you create" (CR 109.5).</summary>
        public bool ExplicitYou { get; init; }

        internal CountedTokenWording? CountWording { get; init; }

        internal override Payments.PaymentPreference? PaymentWish => Count.PaymentWish;

        /// <summary>The one player in this target slot creates and owns the batch (CR 111.2, 608.2b).</summary>
        public Affected.Target? Creator { get; init; }

        internal bool HasTargetPlayerCreator => Creator is { Slot: >= 0, Distributive: false, JoinedSource: null, NoEach: false }
            && !Investigate && !ExplicitYou && CountWording is null;

        private static PredefinedToken Check(PredefinedToken token, bool tapped, bool investigate)
        {
            ArgumentNullException.ThrowIfNull(token);
            if (token.IsAura)
                throw new ArgumentException($"A {token.Name} token is created attached to a creature (CR 111.10j to 111.10r).", nameof(token));
            if (investigate && (token != PredefinedToken.Clue || tapped))
                throw new ArgumentException("To investigate is to create an untapped Clue token (CR 701.16a).", nameof(investigate));
            return token;
        }

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Count is QuantityDef.TriggeringCombatDamage
                && (Investigate || !CardText.Families.PredefinedTokensEffectFamily.SupportsCombatDamage(Token))) return null;
            if (Count.SourceIn(writer) is not { } count) return null;
            if (Creator is not null && !HasTargetPlayerCreator) return null;
            var tapped = Tapped ? ", Tapped: true" : "";
            var investigate = Investigate ? ", Investigate: true" : "";
            if (CountWording is { } placement && (Creator is not null || Investigate || !TokenBatchCount.CanWrite(Count, placement)))
                return null;
            var properties = new List<string>(2);
            if (Creator is { } target) properties.Add($"Creator = {target.SourceIn(writer)}");
            if (ExplicitYou) properties.Add("ExplicitYou = true");
            if (CountWording is { } at) properties.Add($"CountWording = CountedTokenWording.{at}");
            var wording = properties.Count == 0 ? "" : $" {{ {string.Join(", ", properties)} }}";
            return writer.Using("Majik.Core.Tokens", $"new EffectDef.CreatePredefinedTokens({count}, PredefinedToken.{Token.Name}{tapped}{investigate}){wording}");
        }

        internal override bool CanRepeatForAttackers => Count is QuantityDef.Fixed { Value: 1 }
            && Creator is null && !ExplicitYou && !Investigate;

        internal override ValueTask CreateForAttackers(ResolutionContext resolution, IEnumerable<Player> creators) =>
            CreatePredefinedTokenEffect.CreateBatchAsync(Token, 1, Tapped, resolution, creators);

        internal override ValueTask Resolve(EffectContext context)
        {
            var count = Count.Evaluate(context);
            if (count <= 0) return ValueTask.CompletedTask;
            var resolution = context.Resolution;
            var creator = context.Controller;
            if (Creator is { } target)
            {
                // CR 111.2, 608.2b: the still-legal target creates the batch. The count above used the original context.
                if (!HasTargetPlayerCreator || context.Target(target.Slot) is not Player { IsInGame: true } player)
                    return ValueTask.CompletedTask;
                creator = player;
                resolution = resolution.ForTargetlessPlayer(creator);
            }
            return Investigate
                ? new CreatePredefinedTokenEffect(Token, count, investigate: true).ExecuteAsync(resolution)
                : CreatePredefinedTokenEffect.CreateBatchAsync(Token, count, Tapped, resolution, creator);
        }
    }
}
