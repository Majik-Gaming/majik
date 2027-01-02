using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>
    /// Sets the base size or changes the form of the permanents named by a resolving instruction (CR 608.2c,
    /// 611.2c, 613.1d–f, 613.4b). Only the printed characteristics change. Effects on fixed objects expire at
    /// the printed boundary or when the affected object leaves (CR 400.7, 514.2).
    /// These changes are not copiable (CR 707.2).
    /// </summary>
    public sealed record BecomeForm(string? PrintedReference = null) : EffectDef, IChangesAGroup
    {
        /// <summary>The subject when the words name something other than the source.</summary>
        public Affected? Subject { get; init; }

        internal Affected Who => Subject ?? (PrintedReference is { } self ? new Affected.ThisObject(self) : Affected.ThisObject.ThisCreature);
        Affected IChangesAGroup.Who => Who;

        /// <summary>The card type it becomes, or null when it keeps the card types it has.</summary>
        public CardType? Type { get; init; }

        /// <summary>The creature types it gets in place of the ones it had.</summary>
        public Seq<CardSubtype> Subtypes
        {
            get;
            init => field = value.All(CreatureTypes.IsCreatureType) ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }

        /// <summary>The base power, read as the effect resolves (CR 608.2h); null for a form with none.</summary>
        public QuantityDef? Power { get; init; }

        public QuantityDef? Toughness { get; init; }

        public Seq<string> Keywords { get; init; }

        /// <summary>A printed protection ("protection from red", CR 702.16a).</summary>
        public ProtectionGrantDef? Protection { get; init; }

        /// <summary>"Protection from each of that spell's colors": the spell whose cast was the event, as it is or as it
        /// last was on the stack (CR 608.2h). A colorless spell gives none.</summary>
        public bool ProtectionFromThatSpell { get; init; }

        /// <summary>The ability printed in quotes: a triggered ability, or "can't attack unless" (CR 113.2c).</summary>
        public AbilityDef? Quoted { get; init; }

        public bool UntilEndOfTurn { get; init; }

        public DurationDef? Duration { get; init; }

        internal bool EndsThisTurn => (Duration ?? (UntilEndOfTurn ? DurationDef.UntilEndOfTurn : DurationDef.Indefinite))
            == DurationDef.UntilEndOfTurn;

        public bool DurationFirst { get; init; }

        public bool RepeatsDuration { get; init; }

        public bool CannotBeBlocked { get; init; }

        public bool KeywordsFirst { get; init; }

        public bool KeywordsWithoutGains { get; init; }

        public bool ChooseSizeValue { get; init; }

        public SizeWording SizeSyntax { get; init; }

        public enum SizeWording { Has, Possessive, HavePossessive, HaveTarget }

        public bool SaysBaseSize { get; init; }

        public bool ExcludesSourceAfterTarget { get; init; }

        public bool LosesAbilities { get; init; }

        public bool LossAfterSize { get; init; }

        public bool AddsTypes { get; init; }
        public bool GainsAllCreatureTypes { get; init; }

        public Seq<ManaColor> Colors { get; init; }

        public bool ArtifactCreature { get; init; }

        internal override string? SelfWords => Subject?.SelfWords ?? PrintedReference;
        internal override IEnumerable<LinkDef> Links => Subject?.Links ?? [];
        internal override Referent NextReferent => Subject?.AsAntecedent ?? Referent.Source;

        internal override int? JoinedTargetSlot => Subject?.TargetSlot;

        internal override int? ChangedTargetSlot => JoinedTargetSlot;

        internal int? SizeTargetSlot => (Power as QuantityDef.TargetPower)?.Slot ?? (Toughness as QuantityDef.TargetPower)?.Slot;

        internal override string? OptionalQuestion(IReadOnlyList<TargetSpec> targets) =>
            SizeSyntax is SizeWording.HavePossessive or SizeWording.HaveTarget ? "change base power and toughness" : null;

        internal override EffectDef? AtJoinedTarget(int slot) =>
            Subject?.AtTargetSlot(slot) is { } target ? this with { Subject = target } : null;

        internal override EffectDef? OfEarlierTarget(int slot) =>
            Subject is Affected.Target ? this with { Subject = new Affected.Target(slot) } : null;

        internal override EffectDef ChangeAbout(Affected who) => this with { Subject = who, PrintedReference = who.SelfWords };

        internal override Affected? PermanentForFollowingStep() => SaysBaseSize ? Who : null;

        internal override bool ReadsAnnouncedX => Power?.XMultiplier is not (null or 0)
            || Toughness?.XMultiplier is not (null or 0);

        internal override IEnumerable<EffectDef> InnerEffects =>
            Quoted is TriggeredAbilityDef trigger ? [trigger.Effect] : [];

        // The given ability has a firing of its own, so no amount of this event reaches it (CR 603.2).
        internal override TriggerOffer EventAmountNeeds =>
            (Power?.EventAmountOffer ?? TriggerOffer.None) | (Toughness?.EventAmountOffer ?? TriggerOffer.None)
            | (Power?.ObjectAmountOffer ?? TriggerOffer.None) | (Toughness?.ObjectAmountOffer ?? TriggerOffer.None);

        internal override bool ReadsCastSpellColors => ProtectionFromThatSpell;

        // Only a creature form is a gain: "becomes an enchantment" is left without a claim.
        internal override BotIntent Intent => SaysBaseSize ? BotIntent.CombatTrick
            : Type is CardType.Creature ? BotIntent.Buff : BotIntent.None;

        internal override ValueTask Resolve(EffectContext context) =>
            Change(context, (Subject ?? Affected.ThisObject.ThisCreature).Resolve(context));

        ValueTask IChangesAGroup.Change(EffectContext context, IReadOnlyList<object> group) => Change(context, group);

        private ValueTask Change(EffectContext context, IReadOnlyList<object> group)
        {
            if (group.Count == 0) return ValueTask.CompletedTask;
            if (ChooseSizeValue) return ChooseAndChange(context, group);

            // CR 608.2h, 611.2c and 611.2d: fix the subjects and both values before any part of the form applies.
            var who = Subject ?? Affected.ThisObject.ThisCreature;
            var power = Power?.Evaluate(context);
            var toughness = Toughness is not null && Toughness == Power ? power : Toughness?.Evaluate(context);
            var colors = ProtectionFromThatSpell ? context.Resolution.TriggeringCastSpellColors : null;
            using var change = Affecting.ChangeTogether(group);
            foreach (var affected in group)
                if (Affecting.Permanent(affected, who) is { } permanent)
                    Apply(context, permanent, power, toughness, colors);
            return ValueTask.CompletedTask;
        }

        // CR 608.2d: the target is announced first. The controller chooses which value to set as this resolves.
        private async ValueTask ChooseAndChange(EffectContext context, IReadOnlyList<object> group)
        {
            if (group.Count != 1 || Affecting.Permanent(group[0], Who) is not { } target) return;
            var reference = target.Ref;
            var p = Power?.Evaluate(context);
            var t = Toughness?.Evaluate(context);
            if (p is null || t is null) return;
            var basis = context.Controller.Game is { } game ? InstructionWorth.SizeBasis(game)[reference] : null;
            var toughnessFirst = basis is not null && InstructionWorth.PrefersToughness(target, context.Controller,
                p.Value - (basis.Power ?? 0), t.Value - (basis.Toughness ?? 0));
            var powerWords = $"Base power {p}";
            var toughnessWords = $"Base toughness {t}";
            var question = context.Resolution.ForObject(new DecisionContext(DecisionReason.Modes,
                $"Set the base power or base toughness of {target.Name}?")
            {
                View = context.Resolution.Game?.AsSeenBy(context.Controller),
            });
            var choices = await context.Resolution.Decisions.Ask(new ChooseOption(context.Controller, question,
                toughnessFirst ? [toughnessWords, powerWords] : [powerWords, toughnessWords]),
                context.Resolution.Ct).ConfigureAwait(false);
            if (choices is not [var choice] || !target.IsPresentOnBattlefield || target.Ref != reference) return;
            var setPower = (choice == 0) != toughnessFirst;
            Apply(context, target, setPower ? p : null, setPower ? null : t, null);
        }

        private void Apply(EffectContext context, Permanent source, int? power, int? toughness,
            IReadOnlySet<ManaColor>? colors)
        {
            if (ArtifactCreature || AddsTypes)
                Register(TypeEffects.Animation(source, Subtypes, extraTypes: ArtifactCreature ? [CardType.Artifact] : [],
                    untilEndOfTurn: EndsThisTurn, replaceCreatureSubtypes: !AddsTypes && Subtypes.Count > 0));
            else if (Type is not null || Subtypes.Count > 0)
                Register(TypeEffects.Becomes(source, Type, Subtypes, EndsThisTurn,
                    EndsThisTurn && !SaysBaseSize ? [.. Keywords] : null));
            if (GainsAllCreatureTypes) Register(TypeEffects.GrantEveryCreatureTypeForTurn(source));
            if (Colors.Count > 0) Register(ColorEffects.BecomesColors(source, Colors, EndsThisTurn));
            if (LosesAbilities)
                Register(EndsThisTurn ? AbilityEffects.LoseAllUntilEndOfTurn(source) : AbilityEffects.LoseAll(source));
            foreach (var keyword in Keywords)
                if (SaysBaseSize || !EndsThisTurn)
                    Register(KeywordEffect(keyword));
            if (power is not null || toughness is not null)
                Register(PtEffects.AnimatedBasePt(source, power, toughness, EndsThisTurn));
            if (CannotBeBlocked) Register(RuleEffects.Cant(CombatRestriction.CannotBeBlocked, source));
            if (Protection is { } printed) Register(Give(GrantedAbility.Protection(printed.Quality, printed.Text)));
            if (colors is not null)
                foreach (var color in Enum.GetValues<ManaColor>())
                    if (colors.Contains(color))
                    {
                        var from = new ProtectionGrantDef(color.ToString().ToLowerInvariant());
                        Register(Give(GrantedAbility.Protection(from.Quality, from.Text)));
                    }
            if (Quoted is null) return;
            var words = BecomeFormRow.QuotedWords(this)
                ?? throw new NotSupportedException("A given ability has no printed words.");
            if (Quoted is TriggeredAbilityDef trigger)
                Register(Give(GrantedAbility.Triggered(trigger) with { GrantedText = words }));
            else if (Quoted is RuleEffects.StaticAttackRule rule)
            {
                // CR 613.1f: the rule is an ability the permanent was given, so losing all abilities takes it too.
                var marker = new FrameBuildContext.StaticAbility();
                Register(Give(GrantedAbility.Other(words, _ => marker) with { GrantedText = words }));
                Register(RuleEffects.Granted(rule, source, marker));
            }
            DefinedEffect KeywordEffect(string keyword) => EndsThisTurn ? GrantKeywords.ForTurn(source, keyword)
                : Abilities.KeywordTriggers.Has(keyword) ? Give(GrantedAbility.Keyword(keyword))
                : AbilityEffects.Grant(source, keyword);

            DefinedEffect Give(GrantedAbility ability) => AbilityEffects.Gains(source, ability, EndsThisTurn);

            void Register(DefinedEffect effect)
            {
                if (Duration == DurationDef.UntilYourNextTurn) effect.UntilNextTurnOf(context.Controller);
                if (Duration is DurationDef.Conditional condition)
                    effect.BindDuration(condition, context.CurrentSource, context.Controller);
                source.ActiveEffects!.Register(effect, context.Resolution);
            }
        }

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            List<string> set = [];
            if (Subject is { } subject)
            {
                if (subject.SourceIn(writer) is not { } who) return null;
                set.Add($"Subject = {who}");
            }
            if (Type is { } type) set.Add($"Type = CardType.{type}");
            if (Subtypes.Count > 0)
                set.Add($"Subtypes = Seq.Of({string.Join(", ", Subtypes.Select(subtype => $"CardSubtype.{subtype}"))})");
            foreach (var (name, amount) in new[] { (nameof(Power), Power), (nameof(Toughness), Toughness) })
            {
                if (amount is null) continue;
                if (amount.SourceIn(writer) is not { } number) return null;
                set.Add($"{name} = {number}");
            }
            if (Keywords.Count > 0)
                set.Add($"Keywords = Seq.Of({string.Join(", ", Keywords.Select(DefinitionLiterals.Literal))})");
            if (Protection is { } protection)
                set.Add($"Protection = new ProtectionGrantDef({DefinitionLiterals.Literal(protection.Text)})");
            if (ProtectionFromThatSpell) set.Add("ProtectionFromThatSpell = true");
            if (Quoted is { } quoted)
            {
                var ability = quoted is RuleEffects.StaticAttackRule rule
                    ? ConditionalCombatRestrictionFamily.SourceOfGiven(rule, writer)
                    : QuotedAbility.SourceOfGiven(quoted, writer);
                if (ability is null) return null;
                set.Add($"Quoted = {ability}");
            }
            if (UntilEndOfTurn) set.Add("UntilEndOfTurn = true");
            if (ChooseSizeValue) set.Add("ChooseSizeValue = true");
            if (Duration is { } duration)
            {
                var lasts = duration == DurationDef.UntilYourNextTurn
                    ? writer.Using("Majik.Core.Layers", "DurationDef.UntilYourNextTurn")
                    : writer.Duration(duration);
                if (lasts is null) return null;
                set.Add($"Duration = {lasts}");
            }
            if (DurationFirst) set.Add("DurationFirst = true");
            if (RepeatsDuration) set.Add("RepeatsDuration = true");
            if (CannotBeBlocked) set.Add("CannotBeBlocked = true");
            if (KeywordsFirst) set.Add("KeywordsFirst = true");
            if (KeywordsWithoutGains) set.Add("KeywordsWithoutGains = true");
            if (SizeSyntax != SizeWording.Has) set.Add($"SizeSyntax = EffectDef.BecomeForm.SizeWording.{SizeSyntax}");
            if (SaysBaseSize) set.Add("SaysBaseSize = true");
            if (ExcludesSourceAfterTarget) set.Add("ExcludesSourceAfterTarget = true");
            if (LosesAbilities) set.Add("LosesAbilities = true");
            if (LossAfterSize) set.Add("LossAfterSize = true");
            if (AddsTypes) set.Add("AddsTypes = true");
            if (GainsAllCreatureTypes) set.Add("GainsAllCreatureTypes = true");
            if (Colors.Count > 0)
                set.Add($"Colors = Seq.Of({string.Join(", ", Colors.Select(color => $"ManaColor.{color}"))})");
            if (ArtifactCreature) set.Add("ArtifactCreature = true");
            writer.Namespaces.UnionWith(["Majik.Core.Cards.Types", "Majik.Core.ValueObjects"]);
            var reference = PrintedReference is { } self ? writer.Self(self) : "";
            return $"new EffectDef.BecomeForm({reference})"
                + (set.Count == 0 ? "" : " { " + string.Join(", ", set) + " }");
        }
    }
}
