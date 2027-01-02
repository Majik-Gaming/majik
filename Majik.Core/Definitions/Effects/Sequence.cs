using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions.Metadata;

using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Gets +1/+1 and gains flying": the instructions in the order printed, each
    /// done in full before the next (CR 608.2c).</summary>
    public partial record Sequence : EffectDef
    {
        internal override bool WantsTopReveal(Game.GameContext game, ICard? source)
        {
            if (Steps is [PlayersDiscard { IsWholeHand: true, Who: Drawers.Each { Group: DamagedPlayers.Each } },
                PlayersDraw { Who: Drawers.Each { Group: DamagedPlayers.Each }, Count: QuantityDef.Fixed count }])
            {
                // Each player ends with the same hand, so the one who held less gains more. The bot asks whether it held less
                // than its opponents did on average, and keeps a card for its next draw (CR 104.3c).
                int held = 0, opponents = 0;
                foreach (var opponent in game.Opponents)
                {
                    if (!opponent.IsInGame) continue;
                    held += opponent.Zones.Hand.Count;
                    opponents++;
                }
                return game.Self.Zones.Library.Count > count.Value && held > opponents * game.Self.Zones.Hand.Count;
            }
            return Steps.All(step => step.WantsTopReveal(game, source));
        }

        internal override bool GoadsTarget(int slot) => Steps.Any(step => step.GoadsTarget(slot));

        internal override bool ActsOnNothing(Cards.ICard source, Game.GameContext game) =>
            Steps.All(step => step.ActsOnNothing(source, game));

        internal override IEnumerable<EffectDef> InnerEffects => Steps;

        internal override bool ExilesGraveyardTarget(int slot) => Steps.Any(step => step.ExilesGraveyardTarget(slot));
        internal override bool MovesTargetOffBattlefield(int slot) => Steps.Any(step => step.MovesTargetOffBattlefield(slot));

        // A sequence of its own, not the instructions of a spell: its first change is what a later "it" is.
        internal override int? ChangedTargetSlot =>
            GetType() == typeof(Sequence) && Steps is [var first, ..] ? first.ChangedTargetSlot : null;

        internal override EffectDef? OfEarlierTarget(int slot) =>
            GetType() == typeof(Sequence) && Steps is [ModifyPt pump, GrantKeywords grant]
                && pump.OfEarlierTarget(slot) is { } moved
                ? new Sequence(Seq.Of(moved, new GrantKeywords(new Affected.Target(slot), grant.Keywords, grant.Duration))) : null;

        // CR 608.2c: size and combat keywords can be granted by the same resolving ability.
        internal override (ModifyPt Pump, QuantityDef.Scaled? Count)? BlockSizeProjection() =>
            GetType() == typeof(Sequence) && Steps is [ModifyPt pump, GrantKeywords] ? (pump, null) : null;

        // Keywords for the pumped object, or a second pump of the source, stand beside an announced pump (CR 608.2c).
        internal override ModifyPt? AnnouncedPump() => GetType() != typeof(Sequence) ? null : Steps switch
        {
            [ModifyPt first, GrantKeywords grant] when grant.Who == first.Who && grant.Duration == DurationDef.UntilEndOfTurn
                && grant.Keywords.All(k => k.Value is null
                    && CardText.Families.TurnChangeRows.Keywords.Contains(k.Name, StringComparer.Ordinal)) => first,
            [ModifyPt first, ModifyPt { Who: Affected.ThisObject { PrintedReference: not null } } own]
                when CardText.Families.PumpActivationFamily.Changes(own) => first,
            _ => null,
        };

        // Only the plain sequence: another kind keeps its own meaning, and its card is refused.
        internal override EffectDef? WithExileRecorded(bool recorded) =>
            GetType() == typeof(Sequence) && Steps.Any(step => step.WithExileRecorded(recorded) is not null)
                ? new Sequence(new Seq<EffectDef>(Steps.Select(step => step.WithExileRecorded(recorded) ?? step))) : null;
        internal override bool RecordsExile => Steps.Any(step => step.RecordsExile);
        internal override bool ReadsExiled => Steps.Any(step => step.ReadsExiled);

        internal override Payments.PaymentPreference? PaymentWish
        {
            get
            {
                for (var i = 0; i < Steps.Count; i++)
                    if (Steps[i].PaymentWish is { } wish) return wish;
                return null;
            }
        }

        internal override double ModeWorth(Players.Agents.ModeJudge.View view) => Steps.Sum(step => step.ModeWorth(view));
        internal override double DrawReplacementValue => Steps.Sum(step => step.DrawReplacementValue);

        internal override int? ResolutionSacrificeValue(EffectContext context, Permanent fodder)
        {
            var gain = 0;
            foreach (var step in Steps)
            {
                var value = SacrificeGain.OfResolution(step, context, fodder);
                // No other reward makes up for a draw that loses the game (CR 704.5b).
                if (value <= -SacrificeGain.Win) return value;
                gain += value;
            }
            return gain;
        }

        public Sequence(Seq<EffectDef> steps)
        {
            if (steps.Count < 2) throw new ArgumentException("A sequence has at least two steps.", nameof(steps));
            Steps = steps;
        }

        [DefinitionDerived("Instructions projects the steps with their joins and subjects.", typeof(Instructions))]
        public Seq<EffectDef> Steps { get; }

        public override int? DescribeBorrowedTarget()
        {
            foreach (var step in Steps)
                if (step.DescribeBorrowedTarget() is { } slot) return slot;
            return null;
        }

        internal override ShuffleRedraw? ShuffleOfTarget(int slot) =>
            Steps.Select(step => step.ShuffleOfTarget(slot)).FirstOrDefault(shuffle => shuffle is not null);

        internal override WhereX? CountedDamageAt(int slot) =>
            Steps.Select(step => step.CountedDamageAt(slot)).FirstOrDefault(damage => damage is not null);

        internal override DiscardThenDrawThatMany? WholeHandRedraw() =>
            Steps.Select(static step => step.WholeHandRedraw()).FirstOrDefault(static redraw => redraw is not null);

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            CardText.Families.TurnChangeRows.Question(this, targets);

        internal override EffectDef ChangeAbout(Affected who) => new Sequence(Seq.Of([.. Steps.Select(step => step.ChangeAbout(who))]));

        internal override string? SelfWords => Steps.Select(step => step.SelfWords).FirstOrDefault(words => words is not null);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            StepsIn(writer) is { } steps ? $"new EffectDef.Sequence({steps})" : null;

        private protected string? StepsIn(DefinitionSourceWriter writer)
        {
            var steps = Steps.Select(step => step.SourceIn(writer)).ToArray();
            return steps.Contains(null) ? null : $"Seq.Of<EffectDef>({string.Join(",\n                ", steps)})";
        }

        internal override bool ReadsAnnouncedX => Steps.Any(step => step.ReadsAnnouncedX);
        internal override bool OnlyMakesAnnouncedTokens => Steps.All(step => step.OnlyMakesAnnouncedTokens);
        internal override bool HasValueWithoutAnnouncedTokens(Game.GameContext game) =>
            Steps.Any(step => step.HasValueWithoutAnnouncedTokens(game));

        internal override bool MakesAnnouncedTokens
        {
            get
            {
                for (var index = 0; index < Steps.Count; index++)
                    if (Steps[index].MakesAnnouncedTokens) return true;
                return false;
            }
        }


        public override bool DrawsAnnouncedX() => Steps.Any(step => step.DrawsAnnouncedX());

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Steps.Sum(step => step.CardsTakenFromLibrary(probe, player));

        public override int HandOfTargetAfter(int cards) =>
            Steps.Aggregate(cards, static (hand, step) => step.HandOfTargetAfter(hand));

        internal override bool IncludesDamage(Func<DealDamage, bool> includes) => Steps.Any(step => step.IncludesDamage(includes));

        internal override bool IncludesTurnDamagePrevention() => Steps.Any(step => step.IncludesTurnDamagePrevention());

        public override bool TakesLife() => Steps.Any(step => step.TakesLife());

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Steps.Sum(step => step.LifeChange(probe, player));

        internal override bool OnlyGainsInVain(Player self, EffectContext? resolving)
        {
            foreach (var step in Steps)
                if (!step.OnlyGainsInVain(self, resolving)) return false;
            return true;
        }

        internal override Affected.Each? Removes =>
            Steps.Select(step => step.Removes).FirstOrDefault(found => found is not null);

        internal override Majik.Core.Effects.WishTutorEffect? OnlyTakesFromOutside =>
            Steps is [var first, ..] && first.OnlyTakesFromOutside is { } take && Steps.Skip(1).All(step => step.IsOnlyARider)
                ? take : null;

        // A spell of several instructions changes nothing only when each of them says it would change nothing.
        internal override Func<Game.SpellEmptinessProbe, bool>? WouldChangeSpell
        {
            get
            {
                // A draw of X alone is the draw rule's to judge, which may cast it for nothing; beside others it is one more
                // instruction that does nothing at X = 0 (CR 120.8).
                var checks = Steps.Select(step => step.WouldChangeSpell
                    ?? (step is Draw or PlayersDraw && step.ReadsAnnouncedX ? QuantityDef.AnnouncedX.AboveZero : null)).ToArray();
                return checks.Contains(null) ? null : probe => checks.Any(check => check!(probe));
            }
        }

        internal override PutCounters? CountersPlaced() => Steps is
            [PutCounters put, Conditional { Condition: ConditionDef.CountersPutThisWay count }] && count.Follows(put) ? put : null;

        internal override bool ReadsCastSpellPower => Steps.Any(step => step.ReadsCastSpellPower);

        internal override bool NamesTriggeringCast
        {
            get
            {
                for (var index = 0; index < Steps.Count; index++)
                    if (Steps[index].NamesTriggeringCast) return true;
                return false;
            }
        }

        internal override TriggerOffer EventAmountNeeds
        {
            get
            {
                var needs = TriggerOffer.None;
                for (var index = 0; index < Steps.Count; index++)
                    needs |= Steps[index].EventAmountNeeds;
                return needs;
            }
        }

        internal override bool HelpsEachWithCounters(int slot) => Steps.Any(step => step.HelpsEachWithCounters(slot));

        internal override IEnumerable<LinkDef> Links => Steps.SelectMany(step => step.Links);

        // "Gets +1/+0 and gains lifelink": one benefit when every step helps, or every step harms, the same recipients.
        internal override RecipientChange? DescribePaymentBenefit()
        {
            RecipientChange? all = null;
            foreach (var step in Steps)
            {
                if (step.DescribePaymentBenefit() is not { } change
                    || all is { } first && (!first.Who.Equals(change.Who) || first.Helps != change.Helps)) return null;
                all = new(change.Who, change.Helps, change.Temporary && all is not { Temporary: false });
            }

            return all;
        }

        internal override Cards.BotIntent Intent => Steps.Aggregate(Cards.BotIntent.None, (all, step) => all | step.Intent);

        internal override StackTargetOperations StackOperationsAt(int slot)
        {
            var operations = StackTargetOperations.None;
            for (var index = 0; index < Steps.Count; index++)
                operations |= Steps[index].StackOperationsAt(slot);
            return operations;
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            Affected? who = null;
            IReadOnlyList<object> group = [];
            var joined = this as Instructions;
            var readsGroup = joined is not null && HasGroupReference(joined.Subjects);
            (Card Card, ObjectRef Reference)[]? heldGroup = null;
            // CR 400.7, 608.2b–c: keep the original incarnation across instructions, including when two
            // requests name the same card. A move by one step cannot give the next step a new target.
            var targets = joined is not null && context.Resolution.ChosenTargets is { Count: > 1 } chosen
                ? HeldTargets.Take(chosen) : null;
            for (var index = 0; index < Steps.Count; index++)
            {
                if (index > 0 && targets is not null) context = RefreshTargets(context, targets);
                var step = Steps[index];
                if (readsGroup && step is IChangesAGroup fixedChange)
                {
                    if (IsGroupReference(joined!.Subjects[index]))
                    {
                        await fixedChange.Change(context, PresentGroup(heldGroup)).ConfigureAwait(false);
                        who = null;
                        continue;
                    }
                    if (fixedChange.Who is Affected.Each or Affected.Target { Distributive: true }
                        or Affected.ControlledByTarget { AlsoYou: true })
                    {
                        var named = fixedChange.Who.Resolve(context);
                        heldGroup = RememberGroup(named);
                        await fixedChange.Change(context, named).ConfigureAwait(false);
                        who = null;
                        continue;
                    }
                }
                if (step is ReturnFromGraveyard { To: ReturnTo.Battlefield } back
                    && joined is not null && index + 1 < Steps.Count && joined.Subjects.Count != 0
                    && joined.Subjects[index + 1] == StepSubject.It && Steps[index + 1] is CreateRole role
                    && JoinedTargets.Slot(back) == JoinedTargets.Slot(role))
                {
                    // CR 400.7j: "it" is the specific object the preceding instruction put onto the battlefield.
                    who = null;
                    var resolving = context;
                    await back.ThenOnEntrant(resolving, host => role.Attach(resolving, host)).ConfigureAwait(false);
                    index++;
                    continue;
                }
                if (step is PutCounters put && index + 1 < Steps.Count && Steps[index + 1] is Conditional
                    { Condition: ConditionDef.CountersPutThisWay counters, Then: var followUp } && counters.Follows(put))
                {
                    who = null;
                    var placed = put.Apply(context, countOnCreatures: true);
                    if (placed >= counters.Minimum) await followUp.Resolve(context).ConfigureAwait(false);
                    index++;
                    continue;
                }
                // A separately stated subject is evaluated for this instruction (CR 608.2c, 611.2c).
                if (joined is not null && index > 0
                    && (joined.Joins[index - 1] is StepJoin.Sentence or StepJoin.SentenceThen or StepJoin.Paragraph
                        || joined.Subjects.Count != 0 && joined.Subjects[index] == StepSubject.ExplicitGroup)) who = null;
                // "Creatures you control with power 2 or less get +1/+1 and gain trample": what one subject names is fixed once for
                // every change made to it (CR 611.2c), so the 3/3 the first change made of a 2/2 gains trample too.
                if (step is IChangesAGroup change && step is not Untap)
                {
                    if (!change.Who.Equals(who)) (who, group) = (change.Who, change.Who.Resolve(context));
                    await change.Change(context, group).ConfigureAwait(false);
                }
                else
                {
                    who = null;
                    var resolving = step is DealDamage
                        { Amount: QuantityDef.TargetPermanentManaValue value, Recipient: Affected.Target recipient }
                        && value.Slot != recipient.Slot && targets is not null
                        ? WithDepartedAmountTarget(context, targets, value.Slot) : context;
                    if (joined is not null && step is PlayersDiscard discard)
                        await discard.Resolve(resolving, joined: true).ConfigureAwait(false);
                    else await step.Resolve(resolving).ConfigureAwait(false);
                }
            }
        }
        // CR 608.2b, 608.2h: only a target legal at the start of resolution can supply last known information.
        // Give the quantity a view of that object for this step only. It cannot become a legal recipient again.
        private static EffectContext WithDepartedAmountTarget(EffectContext context, HeldTargets targets, int slot)
        {
            if ((uint)slot >= targets.Slots.Count || context.Target(slot) is not null
                || targets.Slots[slot] is not [{ Object: { } reference, Chosen: Permanent original }]
                || ObjectViews.LastSeen(original, reference) is not { } last) return context;
            var chosen = context.Resolution.ChosenTargets.ToArray();
            chosen[slot] = [last];
            return context.WithTargets(chosen);
        }

        private static EffectContext RefreshTargets(EffectContext context, HeldTargets targets)
        {
            var current = context.Resolution.ChosenTargets;
            IReadOnlyList<object>[]? updated = null;
            for (var slot = 0; slot < targets.Slots.Count; slot++)
            {
                var held = targets.Slots[slot];
                if (held.Count == current[slot].Count && held.All(target => ReferenceEquals(target.Chosen, target.Current)))
                    continue;
                (updated ??= [.. current])[slot] = [.. held.Select(target => target.Current).OfType<object>()];
            }
            return updated is null ? context : context.WithTargets(updated);
        }
    }

    /// <summary>A line of two or more instructions read one at a time, "you draw two cards and lose 2 life" (CR 608.2c):
    /// a <see cref="Sequence"/> that records the joins and subjects of the steps for printing and for identifying
    /// newly stated groups during resolution.</summary>
    public sealed record Instructions : Sequence
    {
        public Instructions(Seq<EffectDef> steps)
            : base(steps)
        {
        }

        internal bool HasNamedDiscard
        {
            get
            {
                for (var index = 0; index < Steps.Count; index++)
                    if (Steps[index] is PlayersDiscard) return true;
                return false;
            }
        }

        internal override double OpenHitReward => Steps.Sum(step => step.OpenHitReward);

        // "Destroy all artifacts, then ~ deals damage ...": the damage is counted and dealt after the step before it.
        internal override Players.Agents.SweepForecast.Forecast? ForecastSweep(Game.GameContext game, ICard source,
            Costs.IAlternativeCost? alternative) =>
            Steps is [Destroy { Who: Affected.Each destroyed }, WhereX { Then: DealDamage { Recipient: Affected.Each } hit } after]
                ? Players.Agents.SweepForecast.AfterDestroying(destroyed, after.Amount, hit, game, source) : null;

        internal override int AttackInstructionValue(in AttackInstructionWorth worth)
        {
            var value = 0;
            foreach (var step in Steps) value += step.AttackInstructionValue(worth);
            return value;
        }

        internal override int SelfAttackBatchValue(Permanent source, Player controller) =>
            Steps is [PutCounters placement, CreateCreatureTokens tokens]
                ? (int)TokenTriggerValue.CountedPoints(tokens, controller,
                    source.GetEffectivePower() + SelfAttackTokenValue.CountersOn(source, controller, placement))
                : 0;

        internal override int WatchedDamageInstructionValue(in AttackInstructionWorth worth, int damage)
        {
            var value = 0;
            foreach (var step in Steps) value += step.WatchedDamageInstructionValue(worth, damage);
            return worth.Optional ? worth.ForController(Math.Max(0, worth.ForController(value))) : value;
        }

        internal override bool HasInstructionValue => SequenceWorth.Supports(this);
        internal override bool TakesHostAction(Players.Agents.AttachedHostActionWorth.Action action) =>
            Steps.Any(step => step.TakesHostAction(action));
        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            SequenceWorth.Of(this, game, source, null, givesUp);
        internal override int UntargetedInstructionValue(Game.GameContext game, ICard source) =>
            HasInstructionValue ? SequenceWorth.Untargeted(this, game, source, null)
                : base.UntargetedInstructionValue(game, source);
        internal override int? InstructionTargetValue(Game.GameContext game, object candidate) =>
            HasInstructionValue ? SequenceWorth.Of(this, game, null, candidate) : null;

        /// <summary>The printed words between steps, one fewer than the steps. A new sentence or paragraph
        /// starts a new group during resolution.</summary>
        [DefinitionDerived("Each join is carried by the step after it.")]
        public required Seq<StepJoin> Joins
        {
            get => _joins;
            init => _joins = value.Count == Steps.Count - 1
                ? value
                : throw new ArgumentException("One join between each two steps.", nameof(value));
        }

        /// <summary>How each step prints its subject, one per step, or none when each prints as its own family prints
        /// it. A repeated group subject is evaluated again during resolution.</summary>
        [DefinitionDerived("Each step carries its subject; all-usual reconstructs the empty subjects sequence.")]
        public Seq<StepSubject> Subjects
        {
            get => _subjects;
            init => _subjects = value.Count == 0 || value.Count == Steps.Count && value.Any(s => s != StepSubject.Usual)
                ? value
                : throw new ArgumentException("A subject for each step, not all usual.", nameof(value));
        }

        internal sealed record Step(EffectDef Effect, StepJoin? Join = null, StepSubject Subject = StepSubject.Usual);

        // The first step has no join. Every other join and non-usual subject is recovered in order.
        [DefinitionMember(nameof(Steps))]
        private Seq<Step> TextSteps => new(Steps.Select((effect, i) =>
            new Step(effect, i == 0 ? null : Joins[i - 1], Subjects.Count == 0 ? StepSubject.Usual : Subjects[i])));

        [DefinitionConstructor]
        private static Instructions FromDefinition(Seq<Step> steps)
        {
            if (steps.Count < 2 || steps[0].Join is not null || steps.Skip(1).Any(step => step.Join is null))
                throw new ArgumentException("An instruction has at least two steps, with a join before every step after the first.", nameof(steps));
            return new Instructions(new Seq<EffectDef>(steps.Select(step => step.Effect)))
            {
                Joins = new(steps.Skip(1).Select(step => step.Join!.Value)),
                Subjects = steps.All(step => step.Subject == StepSubject.Usual) ? default : new(steps.Select(step => step.Subject)),
            };
        }

        private readonly Seq<StepJoin> _joins;
        private readonly Seq<StepSubject> _subjects;

        internal override string? SourceInCastTrigger(DefinitionSourceWriter writer) =>
            JoinedRow.IsCounterCastThenTokens(this) ? SourceIn(writer) : null;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (StepsIn(writer) is not { } steps) return null;
            var words = $"Joins = Seq.Of({string.Join(", ", Joins.Select(join => $"EffectDef.StepJoin.{join}"))})";
            if (Subjects.Count > 0)
                words += $", Subjects = Seq.Of({string.Join(", ", Subjects.Select(subject => $"EffectDef.StepSubject.{subject}"))})";
            return $"new EffectDef.Instructions({steps}) {{ {words} }}";
        }
    }

    /// <summary>The printed words between two instructions of one line (CR 608.2c): "and", ", then", a new sentence,
    /// a sentence that opens with "Then", the commas of a list of three or more, and the end of a paragraph.</summary>
    public enum StepJoin
    {
        And,
        CommaThen,
        Sentence,
        SentenceThen,
        Comma,
        CommaAnd,
        Paragraph,
    }

    /// <summary>How a step of a line prints its subject: as its family prints it, with "you" where the family
    /// prints none ("you draw two cards"), with none, carried from the step before ("and lose 2 life"), or with a
    /// pronoun for the permanent an earlier step targeted ("it gains hexproof", "that creature gains trample";
    /// CR 608.2c).</summary>
    public enum StepSubject
    {
        Usual,
        Named,
        Shared,
        It,
        ThatCreature,
        ExplicitGroup,
        EachOfThoseCreatures,
        ThatPermanent,
        ThatArtifact,
        Them,
        They,
        ThoseCreatures,
        TheOtherControls,
        ThatPlayer,
    }

    /// <summary>A continuous change to the objects its subject names (CR 611.2c).</summary>
    private interface IChangesAGroup
    {
        Affected Who { get; }

        ValueTask Change(EffectContext context, IReadOnlyList<object> group);
    }
}
