using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>
/// CR 606 — "+N: [effect].", "−N: [effect]." or "0: [effect].", a loyalty ability of a planeswalker. The number is the
/// change in loyalty counters paid as the cost (CR 606.4), the targets are chosen as the ability is put on the stack
/// (CR 602.2b) and the effect is done as it resolves. The runtime object is the engine's
/// <see cref="LoyaltyAbility"/>, so timing, the once-a-turn use and the cost are judged where they are for every
/// loyalty ability (<c>Activatable.Loyalty</c>, CR 606.3). A variable cost (−X) has no form here.
/// </summary>
public sealed record LoyaltyAbilityDef : FrameDef
{
    public LoyaltyAbilityDef(int change, Seq<TargetSpec> targets, EffectDef effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        DefinitionTargets.RefuseRuntimeBound(targets);
        Change = change;
        Targets = targets;
        Effect = effect;
    }

    /// <summary>The loyalty counters added (positive) or removed (negative) as the cost (CR 606.4).</summary>
    public int Change { get; }

    public Seq<TargetSpec> Targets { get; }

    public EffectDef Effect { get; }

    internal override IEnumerable<LinkDef> Reads => Effect.Links;

    internal override void Materialize(FrameBuildContext context)
    {
        // CR 606.1: a loyalty ability is an ability of a permanent.
        if (context.Card is not Permanent permanent)
            throw new NotSupportedException($"{context.Card.Name}: a loyalty ability needs a permanent.");
        // The family that defines this frame prints its line (#6145); none is named here.
        var description = AbilitySource.PrintedLine(this, out _) ?? $"{permanent.Name}: loyalty ability";
        context.Add(new LoyaltyAbility(
            permanent,
            Change,
            [new ActivatedAbilityDef.BoundEffect(Effect, permanent, description)],
            Targets.Select(spec => TargetRequest.For(spec, Effect)).ToList(),
            (Effect as EffectDef.DividedAmongTargets)?.Division)
        {
            DefinedEffect = Effect,
            OptionalTrade = Effect is EffectDef.WhenYouDo
                { Action: EffectDef.SacrificeOne { Optional: true } sacrifice, Then: var then }
                ? game => sacrifice.Trade(game.Self, permanent, then)
                : null,
        });
    }
}
