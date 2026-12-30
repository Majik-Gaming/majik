using Majik.Core.Abilities;
using Majik.Core.CardText;

namespace Majik.Core.Definitions;

/// <summary>What a player may do with a card of their opening hand (CR 103.6).</summary>
public enum OpeningHandMoment
{
    /// <summary>Begin the game with it on the battlefield (CR 103.6a).</summary>
    BeginOnBattlefield,

    /// <summary>Reveal it; at the beginning of your first upkeep, the instruction (CR 103.6b, 603.7).</summary>
    YourFirstUpkeep,

    /// <summary>Reveal it; at the beginning of the first upkeep of the game, whoever's it is.</summary>
    TheFirstUpkeep,

    /// <summary>Reveal it; at the beginning of your first main phase of the game (CR 505.1).</summary>
    YourFirstMainPhase,
}

/// <summary>An action a card allows from the opening hand (CR 103.6): placing it, or revealing it for a delayed triggered
/// ability that does <see cref="Effect"/> at <see cref="Moment"/> (CR 603.7).</summary>
public sealed record OpeningHandActionDef : FrameDef
{
    public OpeningHandActionDef(OpeningHandMoment moment = OpeningHandMoment.BeginOnBattlefield, EffectDef? effect = null,
        bool momentLast = false)
    {
        if ((moment == OpeningHandMoment.BeginOnBattlefield) != (effect is null))
            throw new ArgumentException("A reveal has a delayed instruction, and beginning on the battlefield has none.",
                nameof(effect));
        Moment = moment;
        Effect = effect;
        MomentLast = momentLast;
    }

    public OpeningHandMoment Moment { get; }

    /// <summary>What the delayed ability does; null for a card that begins on the battlefield.</summary>
    public EffectDef? Effect { get; }

    /// <summary>The words name the moment after the instruction ("scry 3 at the beginning of your first upkeep").</summary>
    public bool MomentLast { get; }

    internal override string? SourceIn(DefinitionSourceWriter writer)
    {
        if (Effect is null) return "new OpeningHandActionDef()";
        writer.Namespaces.Add("Majik.Core.Definitions");
        return Effect.SourceIn(writer) is { } effect
            ? $"new OpeningHandActionDef(OpeningHandMoment.{Moment}, {effect}{(MomentLast ? ", momentLast: true" : "")})" : null;
    }

    internal override void Materialize(FrameBuildContext context) =>
        context.Add(new OpeningHandAbility(this, context.Card));
}
