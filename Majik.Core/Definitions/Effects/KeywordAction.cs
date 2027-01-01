using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>The typed action and its own arguments. A subject and a quantity belong to the instruction, not the action tag.</summary>
internal abstract partial record KeywordActionKind : IDefinitionData;

public abstract partial record EffectDef
{
    /// <summary>One occurrence of a keyword action (CR 701). The host supplies the controller and the subject's binding.</summary>
    internal sealed record KeywordAction(KeywordActionKind Action, Affected? Subject = null, QuantityDef? Amount = null)
        : EffectDef, IUnpaidArm
    {
        // CR 701.50a: a connive is a card and perhaps a counter for the conniving creature's controller.
        internal override Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side) =>
            Action is KeywordActionKind.Connive ? new(false, 0, side, 0) : default;

        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            trigger.Watches(KeywordActionCase.Of(Action).Id);

        bool IUnpaidArm.DescribesUnpaidCost =>
            Action is KeywordActionKind.Blight { EachOpponent: false } && Subject is null && Amount is not null;

        Players.Agents.PaymentOffer? IUnpaidArm.OfferToAvoid(Players.Player payer, ValueObjects.ManaCost mana,
            IReadOnlyList<Costs.ICost>? other, EffectContext context) =>
            Action is KeywordActionKind.Blight { EachOpponent: false } && Amount is QuantityDef.Fixed { Value: var count }
                ? Players.Agents.PaymentOffer.BlightUnless(payer, mana, count, context.SourceCard, other)
                : null;

        internal override Func<Game.SpellEmptinessProbe, bool>? WouldChangeSpell =>
            KeywordActionCase.Of(Action).WouldChangeSpell(this) ?? base.WouldChangeSpell;
        internal override string? SelfWords => (Action as KeywordActionKind.Goad)?.CounterRecipient?.SelfWords
            ?? Subject?.SelfWords;
        internal override int? JoinedTargetSlot => (Subject as Affected.Target)?.Slot;
        internal override EffectDef? AtJoinedTarget(int slot) => Subject is Affected.Target target && Amount?.ReadsTargetSlot != true
            ? this with { Subject = target with { Slot = slot } } : null;
        internal override Affected? PermanentForFollowingStep() =>
            Action is KeywordActionKind.Goad or KeywordActionKind.Suspect ? Subject : null;
        internal override string? PermanentStepWords(string name, bool rider) => Action switch
        {
            KeywordActionKind.Goad => GoadKeywordCase.Word + name,
            KeywordActionKind.Suspect => SuspectKeywordCase.Word + name,
            _ => base.PermanentStepWords(name, rider),
        };
        internal override bool ReadsAnnouncedX => Amount is QuantityDef.X;
        internal override string? OptionalQuestion(IReadOnlyList<TargetSpec> targets) =>
            targets.Count == 0 || Action is KeywordActionKind.Goad { Block: GoadBlockTiming.None }
                ? KeywordActionCase.Of(Action).QuestionOf(this) : null;
        internal override TriggerOffer EventAmountNeeds => Amount?.EventAmountOffer ?? TriggerOffer.None;
        internal override bool HasInstructionValue => (KeywordActionCase.Of(Action).Hosts & InstructionHost.Activation) != 0;
        internal override int InstructionValue(Game.GameContext game, Cards.ICard source, Func<Cards.Permanent, bool>? givesUp) =>
            KeywordActionCase.Of(Action).ActivationValue(this, game, source, givesUp);
        internal override bool ActsOnNothing(Cards.ICard source, Game.GameContext game) =>
            KeywordActionCase.Of(Action).UsesOnlyWhatIsThere && InstructionValue(game, source, null) <= 0;
        internal override void ProjectSequenceWorth(ref Players.Agents.SequenceWorth worth) => worth.Add(this);
        internal override double ModeWorth(Players.Agents.ModeJudge.View view) =>
            Action is KeywordActionKind.Proliferate ? view.Proliferation : base.ModeWorth(view);
        internal override bool GoadsTarget(int slot) =>
            Action is KeywordActionKind.Goad && Subject is Affected.Target target && target.Slot == slot;

        internal override int? InstructionTargetValue(Game.GameContext game, object candidate) =>
            KeywordActionCase.Of(Action).TargetValue(this, game, candidate);

        /// <summary>The cards the action has its player draw (CR 701.50a).</summary>
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Players.Player player) =>
            ReferenceEquals(probe.Controller, player) ? KeywordActionCase.Of(Action).CardsDrawn(this, probe) : 0;

        internal override ValueTask Resolve(EffectContext context) =>
            KeywordActionCase.Of(Action).Resolve(this, context);

        /// <summary>The instruction as an ability on the stack shows it to the players (CR 113.3c).</summary>
        internal string WordsOnTheStack(IReadOnlyList<TargetSpec> targets) =>
            KeywordActionCase.Of(Action).Render(this, new StackWords(targets));

        private sealed class StackWords(IReadOnlyList<TargetSpec> targets) : IRenderer
        {
            public string Render<TNode>(NodeKind kind, TNode node) where TNode : notnull, IEquatable<TNode> => node switch
            {
                Affected.Target target => Target(target.Slot).Description,
                Affected { SelfWords: { } self } => self,
                _ => "it",
            };

            public TargetSpec Target(int slot) => targets[slot];
            public void UseTargets(IReadOnlyList<TargetSpec> targets) => throw new NotSupportedException();
        }

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var subject = Subject?.SourceIn(writer);
            var amount = Amount?.SourceIn(writer);
            if (Subject is not null && subject is null || Amount is not null && amount is null) return null;
            var action = KeywordActionCase.Of(Action).Source(Action, writer);
            return $"new EffectDef.KeywordAction({action}{(subject is null ? "" : $", Subject: {subject}")}{(amount is null ? "" : $", Amount: {amount}")})";
        }
    }
}
