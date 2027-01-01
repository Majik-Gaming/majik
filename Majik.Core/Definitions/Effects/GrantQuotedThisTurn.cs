using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>
    /// CR 113.2c, 611.2c, 613.1f, 514.2. Each named permanent gains its own instance of the quoted ability through cleanup:
    /// a triggered ability, an activated ability or a mana ability. The permanents are fixed as the effect resolves, the
    /// ability is the bearer's, so its controller of the moment decides, pays and chooses (CR 113.8, 603.3a). No standing
    /// subscription: a permanent that arrives later has nothing.
    /// </summary>
    internal sealed record GrantQuotedThisTurn : EffectDef, IChangesAGroup, IPrintsDurationFirst
    {
        public GrantQuotedThisTurn(AbilityDef Ability, Affected Who)
        {
            ArgumentNullException.ThrowIfNull(Ability);
            ArgumentNullException.ThrowIfNull(Who);
            if (!CanGive(Ability))
                throw new ArgumentException("A resolving grant gives a trigger that names no granter, an activation or a plain mana ability.",
                    nameof(Ability));
            this.Ability = Ability;
            this.Who = Who;
        }

        public AbilityDef Ability { get; }

        public Affected Who { get; }

        /// <summary>A printed fact: "Until end of turn, ..." stands before the instruction. Nothing that resolves reads it.</summary>
        internal bool DurationFirst { get; init; }

        bool IPrintsDurationFirst.DurationFirst => DurationFirst;

        EffectDef IPrintsDurationFirst.Printing(bool durationFirst) => this with { DurationFirst = durationFirst };

        // CR 201.5a: a resolving effect gives no granter. CR 602.5c: a limit on uses in a turn is not given here.
        internal static bool CanGive(AbilityDef ability) => ability switch
        {
            TriggeredAbilityDef trigger => !trigger.NamesGranter,
            ActivatedAbilityDef activation => QuotedAbility.IsBattlefieldActivation(activation),
            TapManaDef mana => mana.IsPlainMana && mana.Alternate is null && (mana.Tap || mana.SacrificeSelf),
            _ => false,
        };

        private EffectDef? Inner => Ability switch
        {
            TriggeredAbilityDef trigger => trigger.Effect,
            ActivatedAbilityDef activation => activation.Effect,
            _ => null,
        };

        internal override IEnumerable<EffectDef> InnerEffects => Inner is { } effect ? [effect] : [];

        // The given ability has a firing of its own, so no amount of the giver's event reaches it (CR 603.2).
        internal override TriggerOffer EventAmountNeeds => TriggerOffer.None;

        internal override int? ChangedTargetSlot => Who is Affected.Target target ? target.Slot : null;

        internal override Referent NextReferent => Who.AsAntecedent;

        internal override string? SelfWords => Who.SelfWords;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override bool ActsOnNothing(Cards.ICard source, Game.GameContext game) =>
            Who is Affected.Each group && !group.PicksAny(game.Self, 0);

        internal override Func<Game.SpellEmptinessProbe, bool>? WouldChangeSpell =>
            Who is Affected.Each group ? probe => group.PicksAny(probe.Caster, probe.X ?? 0) : null;

        // Help like a keyword is, when what is given is read as good for its bearer's controller; else nothing is claimed.
        public override RecipientChange? DescribeRecipientChange() =>
            Players.Agents.QuotedGrantWorth.IsAGift(Ability) ? new(Who, Helps: true, Temporary: true) : null;

        internal override Cards.BotIntent Intent => Cards.BotIntent.Buff | Cards.BotIntent.CombatTrick
            | (Who is Affected.Target && Players.Agents.QuotedGrantWorth.IsAGift(Ability) ? Cards.BotIntent.BenefitsTarget : Cards.BotIntent.None);

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            TurnChangeRows.Question(this, targets);

        internal override EffectDef ChangeAbout(Affected who) =>
            new GrantQuotedThisTurn(Ability, who) { DurationFirst = DurationFirst };

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who || QuotedAbility.SourceOfGiven(Ability, writer) is not { } ability) return null;
            return $"new EffectDef.GrantQuotedThisTurn({ability}, {who})" + (DurationFirst ? " { DurationFirst = true }" : "");
        }

        internal override ValueTask Resolve(EffectContext context) => Change(context, Who.Resolve(context));

        ValueTask IChangesAGroup.Change(EffectContext context, IReadOnlyList<object> group) => Change(context, group);

        private ValueTask Change(EffectContext context, IReadOnlyList<object> group)
        {
            if (group.Count == 0) return ValueTask.CompletedTask;
            var given = Given(Ability);
            using var change = Affecting.ChangeTogether(group);
            // CR 608.2b-c: two requests that name one permanent give it one instance.
            HashSet<object>? seen = group.Count > 1 ? new(ReferenceEqualityComparer.Instance) : null;
            foreach (var affected in group)
            {
                if (seen is not null && !seen.Add(affected)) continue;
                if (Affecting.Permanent(affected, Who) is not { } bearer) continue;
                bearer.ActiveEffects!.Register(AbilityEffects.Gains(bearer, given), context.Resolution);
            }
            return ValueTask.CompletedTask;
        }

        private static GrantedAbility Given(AbilityDef ability) => ability switch
        {
            TriggeredAbilityDef trigger => GrantedAbility.Triggered(trigger),
            ActivatedAbilityDef activation => StaticActivatedAbilityGrant.Granted(activation),
            TapManaDef mana => Mana(mana),
            _ => throw new NotSupportedException($"A {ability.GetType().Name} is not given by a resolving effect."),
        };

        // CR 605.1a: one mana ability for each output, the bearer's own.
        private static GrantedAbility Mana(TapManaDef mana)
        {
            var outputs = mana.Outputs.Select(ManaCost.Parse).ToArray();
            return new GrantedAbility(mana, bearer =>
            {
                var you = bearer.Controller ?? bearer.Owner!;
                return [.. outputs.Select(output => mana.Plain(bearer, you, output, canActivate: null))];
            });
        }
    }
}
