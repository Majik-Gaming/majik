using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>What a triggered ability watches for (CR 603.1), as data.</summary>
public abstract record TriggerDef : IDefinitionData
{
    private TriggerDef() { }

    /// <summary>The condition for the ability of <paramref name="source"/> that
    /// <paramref name="builtFor"/> was given; "you" is read off the ability as it triggers
    /// (CR 603.3a), so a stolen or copied source's ability is its controller's.</summary>
    internal abstract ITriggerCondition Bind(ICard source, Player builtFor);

    /// <summary>The words after the source's name in the ability's description.</summary>
    internal abstract string Words { get; }

    /// <summary>"When this [permanent] enters" (CR 603.6a).</summary>
    public sealed record EntersSelf : TriggerDef
    {
        internal override string Words => "enters";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Triggers.OnEnterBattlefieldSelf(source);
    }

    /// <summary>"When this [permanent] dies" (CR 603.6c, 603.10a, 700.4).</summary>
    public sealed record DiesSelf : TriggerDef
    {
        internal override string Words => "dies";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => ThisLeavesTheBattlefield.Dies;
    }

    /// <summary>"Whenever this creature attacks" (CR 508.3a): declared as an attacker, not one put
    /// onto the battlefield attacking.</summary>
    public sealed record AttacksSelf : TriggerDef
    {
        internal override string Words => "attacks";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Triggers.OnAttackSelf(source);
    }

    /// <summary>"When this creature enters or dies": one ability that triggers once for each of the two events
    /// (CR 603.2), not two abilities. The entry is read on the board after the move (CR 603.6a); the death looks
    /// back at the creature as it left (CR 603.6c, 603.10a, 700.4).</summary>
    public sealed record EntersOrDiesSelf : TriggerDef
    {
        internal override string Words => "enters or dies";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => ThisEntersOrDies.Instance;
    }

    /// <summary>"Whenever this creature enters or attacks": one ability that triggers once for each of the two
    /// events (CR 603.2). An attack is the declaration of this creature as an attacker (CR 508.3a); one put onto
    /// the battlefield attacking was never declared (CR 508.4).</summary>
    public sealed record EntersOrAttacksSelf : TriggerDef
    {
        internal override string Words => "enters or attacks";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => new EntersOrAttacks(source);

        /// <summary>It watches two kinds of event, so it reports the common one and answers for each kind itself:
        /// a move is read after it has happened, an attack as it is declared, every other event not at all.</summary>
        private sealed class EntersOrAttacks(ICard source) : ITriggerCondition
        {
            public Type EventType => typeof(GameEvent);

            ZoneTriggerTiming ITriggerCondition.ZoneTiming => ZoneTriggerTiming.Ordinary;

            ZoneTriggerTiming ITriggerCondition.TimingFor(GameEvent e) =>
                e is CardMovedEvent or CreatureAttacksEvent ? ZoneTriggerTiming.Ordinary : ZoneTriggerTiming.Inapplicable;

            public bool Matches(GameEvent e, ITriggeredAbility ability) => e switch
            {
                CardMovedEvent move => move.ToZone == ZoneType.Battlefield && ReferenceEquals(move.ArrivedCard, source),
                CreatureAttacksEvent attack => ReferenceEquals(attack.Attacker, source),
                _ => false,
            };
        }
    }

    /// <summary>"Whenever a land you control enters" (CR 603.6a): once for each land (CR 603.2c).</summary>
    public sealed record LandEntersUnderYourControl : TriggerDef
    {
        internal override string Words => "a land you control enters";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Triggers.OnLandEntersUnderControl(builtFor);
    }

    /// <summary>"Whenever this creature deals combat damage to an opponent" (CR 510.2, 603.2). The
    /// opponent and the amount are this firing's "that player" and "that much".</summary>
    public sealed record CombatDamageToAnOpponent : TriggerDef
    {
        internal override string Words => "deals combat damage to an opponent";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CombatDamageDealtEvent>((e, ability) =>
            {
                if (ability is not TriggeredAbility firing || e.Amount <= 0 || !ReferenceEquals(e.SourceCard, source)
                    || e.TargetPlayer is not { } damaged || ReferenceEquals(damaged, Triggers.You(ability, builtFor)))
                    return false;
                firing.SetTriggeringPlayer(damaged);
                firing.SetTriggeringAmount(e.Amount);
                return true;
            });
    }

    /// <summary>"Whenever one or more creatures you control [that match] deal combat damage to a
    /// player" (CR 510.2, 603.2c): once for each player hit at one time, matched as the damage has
    /// been dealt.</summary>
    public sealed record YourCreaturesHitAPlayer(ObjectFilter Creatures) : TriggerDef
    {
        internal override string Words => "your creatures deal combat damage to a player";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CreaturesHitPlayer>((e, ability) =>
            {
                var you = Triggers.You(ability, builtFor);
                if (!ReferenceEquals(e.Controller, you)) return false;
                var bearer = ability.Source as Permanent;
                var scope = new Effects.LiveScope(bearer, you, bearer?.ActiveEffects ?? e.Creatures[0].ActiveEffects);
                return e.Creatures.Any(creature => Effects.LiveDefinition.Matches(Creatures, scope, creature));
            });
    }

    /// <summary>"At the beginning of [step] on your turn" (CR 503.1a, 507.2, 603.2).</summary>
    public sealed record YourStep(StepStateType Step) : TriggerDef
    {
        internal override string Words => $"beginning of your {Step}";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Triggers.OnStepBegin(builtFor, Step);
    }
}

/// <summary>
/// "When/Whenever/At [event], [effect]" (CR 603.1), with its targets chosen as it is put on the
/// stack (CR 603.3d). The one frame of a definition card's triggered ability.
/// </summary>
public sealed record TriggeredAbilityDef : FrameDef
{
    public TriggeredAbilityDef(TriggerDef when, EffectDef effect, Seq<TargetSpec> targets = default)
    {
        ArgumentNullException.ThrowIfNull(when);
        ArgumentNullException.ThrowIfNull(effect);
        DefinitionTargets.RefuseRuntimeBound(targets);
        When = when;
        Effect = effect;
        Targets = targets;
    }

    public TriggerDef When { get; }

    public EffectDef Effect { get; }

    public Seq<TargetSpec> Targets { get; }

    internal override IEnumerable<LinkDef> Reads => Effect.Links;

    /// <summary>"[When], this creature gets +P/+T until end of turn": fixed amounts, no targets, and
    /// only the object the ability triggered from (CR 400.7, 611.2c, 613.4c, 514.2).</summary>
    internal static TriggeredAbilityDef SelfPump(TriggerDef when, int power, int toughness) => new(when,
        new EffectDef.ModifyPt(new Affected.ThisObject(), new QuantityDef.Fixed(power),
            new QuantityDef.Fixed(toughness), DurationDef.UntilEndOfTurn));

    internal override void Materialize(FrameBuildContext context) => context.Add(Build(context.Card, context.Owner));

    /// <summary>The ability this frame gives <paramref name="card"/>, built for
    /// <paramref name="builtFor"/>: what <see cref="Materialize"/> adds, and what a card factory
    /// that still builds its own card adds (#5964).</summary>
    internal TriggeredAbility Build(ICard card, Player builtFor) => Build(card, builtFor, restored: null);

    /// <summary>
    /// As <see cref="Build(ICard, Player)"/>. With <paramref name="restored"/>, the ability is the firing a
    /// copy of the game carries (#6048): it takes the identity that firing had and none from the copy's own
    /// id sequence, replay slots or clock. The frame is the whole of the ability, so the one built over the
    /// copy's bearer is the one the live game built (CR 113.7a, 603.3a); its program is this frame.
    /// </summary>
    internal TriggeredAbility Build(ICard card, Player builtFor, TriggerIdentity? restored)
    {
        var effect = Effect;
        var description = $"{card.Name}: {When.Words}";
        // #5964 — a landfall self-pump says what it does: it has no target and no linked choice (CR 603.3).
        if (When is TriggerDef.LandEntersUnderYourControl && Targets.Count == 0
            && effect is EffectDef.ModifyPt
            {
                Who: Affected.ThisObject, Power: QuantityDef.Fixed power, Toughness: QuantityDef.Fixed toughness,
            } pump && pump.Duration == DurationDef.UntilEndOfTurn)
            description += $", it gets {power.Value:+#;-#;+0}/{toughness.Value:+#;-#;+0} until end of turn";

        return new TriggeredAbility(
            source: card, controller: builtFor, condition: When.Bind(card, builtFor),
            targets: null,
            effects: [new Effect(description, resolution => effect.Resolve(new EffectContext(resolution, card)))],
            interveningIf: null,
            activeZones: [ZoneType.Battlefield],
            targetRequests: Targets.Select(spec => TargetRequest.For(spec, effect.Intent)).ToList(),
            activeWhen: null, modeRequest: null, damageDivision: null, optionalPrompt: null,
            interveningIfFor: null, targetRequestsFor: null, restored: restored)
        {
            Program = TriggerProgram.OfFrame(this),
        };
    }
}
