using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Primitives;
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
    public sealed record BecomeForm(string PrintedReference) : EffectDef
    {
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

        internal override string SelfWords => PrintedReference;

        internal override IEnumerable<EffectDef> InnerEffects =>
            Quoted is TriggeredAbilityDef trigger ? [trigger.Effect] : [];

        // The given ability has a firing of its own, so no amount of this event reaches it (CR 603.2).
        internal override TriggerOffer EventAmountNeeds => Power?.EventAmountOffer ?? TriggerOffer.None;

        internal override bool ReadsCastSpellColors => ProtectionFromThatSpell;

        // Only a creature form is a gain: "becomes an enchantment" is left without a claim.
        internal override BotIntent Intent => Type is CardType.Creature ? BotIntent.Buff : BotIntent.None;

        internal override ValueTask Resolve(EffectContext context)
        {
            // CR 400.7: a source that left is another object now, even if the card is back.
            if (context.CurrentSource is not { IsPresentOnBattlefield: true, ActiveEffects: { } effects } source)
                return ValueTask.CompletedTask;

            // CR 608.2h: both are read before any of the new form applies.
            var power = Power?.Evaluate(context);
            var toughness = Toughness?.Evaluate(context);
            var colors = ProtectionFromThatSpell ? context.Resolution.TriggeringCastSpellColors : null;

            using var change = Fx.ChangeTogether(effects);
            // A keyword for the turn is part of the one effect that changes the types (CR 613.6).
            IReadOnlyList<string> forTheTurn = UntilEndOfTurn ? [.. Keywords] : [];
            if (Type is not null || Subtypes.Count > 0 || forTheTurn.Count > 0)
                Register(TypeEffects.Becomes(source, Type, Subtypes, UntilEndOfTurn, forTheTurn));
            if (power is { } p && toughness is { } t)
                Register(PtEffects.AnimatedBasePt(source, p, t, UntilEndOfTurn));
            if (!UntilEndOfTurn)
                foreach (var keyword in Keywords)
                    Register(Abilities.KeywordTriggers.Has(keyword) ? Give(GrantedAbility.Keyword(keyword))
                        : AbilityEffects.Grant(source, keyword));
            if (Protection is { } printed) Register(Give(GrantedAbility.Protection(printed.Quality, printed.Text)));
            if (colors is not null)
                foreach (var color in Enum.GetValues<ManaColor>())
                    if (colors.Contains(color))
                    {
                        var from = new ProtectionGrantDef(color.ToString().ToLowerInvariant());
                        Register(Give(GrantedAbility.Protection(from.Quality, from.Text)));
                    }
            if (Quoted is null) return ValueTask.CompletedTask;
            var words = BecomeFormRow.QuotedWords(this)
                ?? throw new NotSupportedException("A given ability has no printed words.");
            if (Quoted is TriggeredAbilityDef trigger)
                Register(Give(GrantedAbility.Triggered(trigger) with { GrantedText = words }));
            else if (Quoted is RuleEffects.StaticAttackRule rule)
            {
                // CR 613.1f: the rule is an ability the permanent was given, so losing all abilities takes it too.
                var marker = new FrameBuildContext.StaticAbility();
                Register(Give(new GrantedAbility(new AbilityDef.Other(words), _ => [marker]) { GrantedText = words }));
                Register(RuleEffects.Granted(rule, source, marker));
            }
            return ValueTask.CompletedTask;

            DefinedEffect Give(GrantedAbility ability) => AbilityEffects.Gains(source, ability, UntilEndOfTurn);

            void Register(ContinuousEffect effect) => effects.Register(effect, context.Resolution);
        }

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            List<string> set = [];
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
            writer.Namespaces.UnionWith(["Majik.Core.Cards.Types", "Majik.Core.ValueObjects"]);
            return $"new EffectDef.BecomeForm({writer.Self(PrintedReference)})"
                + (set.Count == 0 ? "" : " { " + string.Join(", ", set) + " }");
        }
    }
}
