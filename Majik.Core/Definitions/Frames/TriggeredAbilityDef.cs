using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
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

    /// <summary>"Whenever this creature attacks" (CR 508.3a): declared as an attacker, not one put
    /// onto the battlefield attacking.</summary>
    public sealed record AttacksSelf : TriggerDef
    {
        internal override string Words => "attacks";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Triggers.OnAttackSelf(source);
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

    internal override void Materialize(FrameBuildContext context)
    {
        var card = context.Card;
        var effect = Effect;
        context.Add(new TriggeredAbility(card, context.Owner, When.Bind(card, context.Owner),
            effects: [new Effect($"{card.Name}: {When.Words}",
                resolution => effect.Resolve(new EffectContext(resolution, card)))],
            activeZones: [ZoneType.Battlefield],
            targetRequests: Targets.Select(spec => TargetRequest.For(spec, effect.Intent)).ToList()));
    }
}
