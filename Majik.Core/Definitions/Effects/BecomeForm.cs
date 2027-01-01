using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>
    /// "[The source] becomes a 5/5 Treefolk creature with ...": the source takes a new form, as data (CR 205.1a, 400.7,
    /// 611.2c, 613.1d, 613.1f, 613.4b). With a <see cref="Type"/> the permanent has that card type and no other; with none
    /// it keeps its card types and only its creature types are replaced. What it is given is there until it leaves, or
    /// until cleanup (CR 514.2); its name, color, mana value, counters and printed abilities stay. The effect is no
    /// copiable value (CR 707.2).
    /// </summary>
    public sealed record BecomeForm(string PrintedReference) : EffectDef, IChangesAGroup
    {
        /// <summary>The subject when the words name something other than the source.</summary>
        public Affected? Subject { get; init; }

        internal Affected Who => Subject ?? new Affected.ThisObject(PrintedReference);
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

        public bool DurationFirst { get; init; }

        public bool RepeatsDuration { get; init; }

        public bool SaysBaseSize { get; init; }

        public bool ExcludesSourceAfterTarget { get; init; }

        public bool LosesAbilities { get; init; }

        public bool LossAfterSize { get; init; }

        public bool AddsTypes { get; init; }

        public Seq<ManaColor> Colors { get; init; }

        public bool ArtifactCreature { get; init; }

        internal override string? SelfWords => Subject?.SelfWords ?? (PrintedReference.Length > 0 ? PrintedReference : null);
        internal override IEnumerable<LinkDef> Links => Subject?.Links ?? [];
        internal override Referent NextReferent => Subject?.AsAntecedent ?? Referent.Source;

        internal override int? JoinedTargetSlot => Subject switch
        {
            Affected.Target target => target.Slot,
            Affected.ControlledByTarget group => group.Slot,
            _ => null,
        };

        internal override int? ChangedTargetSlot => JoinedTargetSlot;

        internal override EffectDef? AtJoinedTarget(int slot) => Subject switch
        {
            Affected.Target target => this with { Subject = target with { Slot = slot } },
            Affected.ControlledByTarget group => this with { Subject = group with { Slot = slot } },
            _ => null,
        };

        internal override bool ReadsAnnouncedX => Power?.XMultiplier is not (null or 0)
            || Toughness?.XMultiplier is not (null or 0);

        internal override IEnumerable<EffectDef> InnerEffects =>
            Quoted is TriggeredAbilityDef trigger ? [trigger.Effect] : [];

        // The given ability has a firing of its own, so no amount of this event reaches it (CR 603.2).
        internal override TriggerOffer EventAmountNeeds =>
            (Power?.EventAmountOffer ?? TriggerOffer.None) | (Toughness?.EventAmountOffer ?? TriggerOffer.None);

        internal override bool ReadsCastSpellColors => ProtectionFromThatSpell;

        // Only a creature form is a gain: "becomes an enchantment" is left without a claim.
        internal override BotIntent Intent => SaysBaseSize ? BotIntent.CombatTrick
            : Type is CardType.Creature ? BotIntent.Buff : BotIntent.None;

        internal override ValueTask Resolve(EffectContext context) => Change(context, Who.Resolve(context));

        ValueTask IChangesAGroup.Change(EffectContext context, IReadOnlyList<object> group) => Change(context, group);

        private ValueTask Change(EffectContext context, IReadOnlyList<object> group)
        {
            if (group.Count == 0) return ValueTask.CompletedTask;

            // CR 608.2h, 611.2c–d: fix the subjects and both values before any part of the form applies.
            var who = Who;
            var power = Power?.Evaluate(context);
            var toughness = Toughness is not null && Toughness == Power ? power : Toughness?.Evaluate(context);
            var colors = ProtectionFromThatSpell ? context.Resolution.TriggeringCastSpellColors : null;
            using var change = Affecting.ChangeTogether(group);
            foreach (var affected in group)
                if (Affecting.Permanent(affected, who) is { } permanent)
                    Apply(context, permanent, power, toughness, colors);
            return ValueTask.CompletedTask;
        }

        private void Apply(EffectContext context, Permanent source, int? power, int? toughness,
            IReadOnlySet<ManaColor>? colors)
        {
            if (ArtifactCreature || AddsTypes)
                Register(TypeEffects.Animation(source, Subtypes, extraTypes: ArtifactCreature ? [CardType.Artifact] : [],
                    untilEndOfTurn: UntilEndOfTurn));
            else if (Type is not null || Subtypes.Count > 0)
                Register(TypeEffects.Becomes(source, Type, Subtypes, UntilEndOfTurn,
                    UntilEndOfTurn && !SaysBaseSize ? [.. Keywords] : null));
            if (Colors.Count > 0) Register(ColorEffects.BecomesColors(source, Colors, UntilEndOfTurn));
            if (LosesAbilities)
                Register(UntilEndOfTurn ? AbilityEffects.LoseAllUntilEndOfTurn(source) : AbilityEffects.LoseAll(source));
            foreach (var keyword in Keywords)
                if (SaysBaseSize || !UntilEndOfTurn)
                    Register(UntilEndOfTurn ? AbilityEffects.GrantUntilEndOfTurn(source, keyword)
                        : Abilities.KeywordTriggers.Has(keyword) ? Give(GrantedAbility.Keyword(keyword))
                        : AbilityEffects.Grant(source, keyword));
            if (power is { } p && toughness is { } t)
                Register(PtEffects.AnimatedBasePt(source, p, t, UntilEndOfTurn));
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
            DefinedEffect Give(GrantedAbility ability) => AbilityEffects.Gains(source, ability, UntilEndOfTurn);

            void Register(ContinuousEffect effect) => source.ActiveEffects!.Register(effect, context.Resolution);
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
            if (DurationFirst) set.Add("DurationFirst = true");
            if (RepeatsDuration) set.Add("RepeatsDuration = true");
            if (SaysBaseSize) set.Add("SaysBaseSize = true");
            if (ExcludesSourceAfterTarget) set.Add("ExcludesSourceAfterTarget = true");
            if (LosesAbilities) set.Add("LosesAbilities = true");
            if (LossAfterSize) set.Add("LossAfterSize = true");
            if (AddsTypes) set.Add("AddsTypes = true");
            if (Colors.Count > 0)
                set.Add($"Colors = Seq.Of({string.Join(", ", Colors.Select(color => $"ManaColor.{color}"))})");
            if (ArtifactCreature) set.Add("ArtifactCreature = true");
            writer.Namespaces.UnionWith(["Majik.Core.Cards.Types", "Majik.Core.ValueObjects"]);
            return $"new EffectDef.BecomeForm({writer.Self(PrintedReference)})"
                + (set.Count == 0 ? "" : " { " + string.Join(", ", set) + " }");
        }
    }
}
