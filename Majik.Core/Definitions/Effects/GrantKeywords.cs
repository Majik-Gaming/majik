using Majik.Core.Abilities;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Gains flying and first strike until end of turn": a layer 6 effect for each
    /// keyword, in printed order (CR 613.1f), that ends in cleanup (CR 514.2).</summary>
    public sealed record GrantKeywords : EffectDef, IChangesAGroup, IPrintsDurationFirst
    {
        public GrantKeywords(Affected who, Seq<AbilityDef.Keyword> keywords, DurationDef duration)
        {
            ArgumentNullException.ThrowIfNull(who);
            if (keywords.Count == 0) throw new ArgumentException("At least one keyword.", nameof(keywords));
            if (keywords.Any(k => k.Value is not null))
                throw new ArgumentException("A keyword with a number is not granted by this node yet.", nameof(keywords));
            if (duration != DurationDef.UntilEndOfTurn && duration is not DurationDef.Conditional)
                throw new ArgumentException("Only a timed or conditional grant is built.", nameof(duration));
            Who = who;
            Keywords = keywords;
            Duration = duration;
        }

        internal override int? ChangedTargetSlot => Who is Affected.Target target ? target.Slot : null;

        internal override EffectDef? OfEarlierTarget(int slot) =>
            Who is Affected.Target ? new GrantKeywords(new Affected.Target(slot), Keywords, Duration) : null;

        public Affected Who { get; }

        public Seq<AbilityDef.Keyword> Keywords { get; }

        public DurationDef Duration { get; }

        /// <inheritdoc cref="ModifyPt.DurationFirst"/>
        internal bool DurationFirst { get; init; }

        bool IPrintsDurationFirst.DurationFirst => DurationFirst;

        EffectDef IPrintsDurationFirst.Printing(bool durationFirst) => this with { DurationFirst = durationFirst };

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            CardText.Families.TurnChangeRows.Question(this, targets);

        internal override Func<Game.SpellEmptinessProbe, bool>? WouldChangeSpell =>
            Who is Affected.Each group ? probe => group.PicksAny(probe.Caster, probe.X ?? 0) : null;

        internal override EffectDef ChangeAbout(Affected who) => new GrantKeywords(who, Keywords, Duration) { DurationFirst = DurationFirst };

        internal override bool ActsOnNothing(Cards.ICard source, Game.GameContext game) =>
            Who is Affected.Each group && !group.PicksAny(game.Self, 0);

        internal override Referent NextReferent => Who.AsAntecedent;

        internal override string? SelfWords => Who.SelfWords ?? (Duration as DurationDef.Conditional)?.SourceWords;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            writer.Duration(Duration) is { } lasts && Who.SourceIn(writer) is { } who
                ? writer.Using("Majik.Core.Layers", $"new EffectDef.GrantKeywords({who}, Seq.Of("
                    + string.Join(", ", Keywords.Select(k => $"new AbilityDef.Keyword({DefinitionLiterals.Literal(k.Name)})"))
                    + $"), {lasts})" + (DurationFirst ? " { DurationFirst = true }" : ""))
                : null;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        private static bool IsCombatKeyword(string name) => KeywordGrants.Has(name, KeywordGrants.Use.CombatTrick);

        private bool HelpsRecipient => Keywords is [{ Name: var name }] && IsCombatKeyword(name);

        /// <summary>Whether having the keyword is good for the permanent that gets it.</summary>
        internal static bool IsGood(string name) =>
            KeywordGrants.Has(name, KeywordGrants.Use.Helpful)
            || Abilities.Landwalk.Find(name) is not null
            || name.StartsWith(Abilities.KeywordNames.ProtectionPrefix, StringComparison.OrdinalIgnoreCase);

        // Helps only when every keyword of the list does.
        public override RecipientChange? DescribeRecipientChange() =>
            Keywords.All(k => IsGood(k.Name)) ? new(Who, true, Duration == DurationDef.UntilEndOfTurn) : null;

        internal override Cards.BotIntent Intent => Cards.BotIntent.Buff | Cards.BotIntent.CombatTrick
            | (Who is Affected.Target && HelpsRecipient ? Cards.BotIntent.BenefitsTarget : Cards.BotIntent.None);

        internal override int WorthReturningPermanent(Players.Player payer, Cards.Permanent source) =>
            Who is Affected.ThisObject && source.Controller == payer &&
            Keywords is [{ Name: var keyword }] && keyword.Equals("indestructible", StringComparison.OrdinalIgnoreCase)
                && Players.Agents.SacrificeSituation.SavedBy(source, "indestructible")
                    ? Players.Agents.SacrificeTradePolicy.Value(source) : 0;

        internal override ValueTask Resolve(EffectContext context) => Change(context, Who.Resolve(context));

        ValueTask IChangesAGroup.Change(EffectContext context, IReadOnlyList<object> group) => Change(context, group);

        private ValueTask Change(EffectContext context, IReadOnlyList<object> group)
        {
            if (Duration != DurationDef.UntilEndOfTurn && Duration is not DurationDef.Conditional)
                throw new NotSupportedException($"A {Duration.GetType().Name} duration is not supported.");
            using var change = Affecting.ChangeTogether(group);
            foreach (var affected in group)
            {
                if (Affecting.Permanent(affected, Who) is not { } creature) continue;
                foreach (var keyword in Keywords)
                {
                    if (Duration is DurationDef.Conditional condition)
                        creature.ActiveEffects!.Register(AbilityEffects.GrantWhile(
                            creature, keyword.Name, context.CurrentSource, context.Controller, condition), context.Resolution);
                    else
                        GrantTo(creature, keyword.Name);
                }
            }
            return ValueTask.CompletedTask;
        }

        /// <summary>CR 601.2i, 400.7a: one grant changes the spell and the permanent it becomes.</summary>
        internal static void GrantToCommittedSpell(ContinuousEffectsService effects, Cards.Permanent spell, string keyword)
        {
            if (spell.Zone != Zones.ZoneType.Stack) return;
            effects.Register(AbilityEffects.GrantUntilEndOfTurn(spell, keyword, ObjectTracking.CommittedSpell));
            spell.NoteCommittedKeywordGrant();
        }

        /// <summary>One keyword given to one permanent until end of turn (CR 613.1f). Protection is an ability object
        /// that the protection rules read (CR 702.16), and a keyword that is a triggered ability is one that triggers
        /// (<see cref="Abilities.KeywordTriggers"/>), so each is given as one; the other keywords are read by name.</summary>
        internal static void GrantTo(Cards.Permanent creature, string keyword) =>
            creature.ActiveEffects!.Register(ForTurn(creature, keyword));

        internal static DefinedEffect ForTurn(Cards.Permanent creature, string keyword)
        {
            const string protection = "protection from ";
            return keyword.StartsWith(protection, StringComparison.OrdinalIgnoreCase)
                ? AbilityEffects.Gains(creature, GrantedAbility.Protection(keyword[protection.Length..]))
                : AbilityEffects.GrantUntilEndOfTurn(creature, keyword);
        }
    }
}
