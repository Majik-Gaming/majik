using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>
/// CR 702.108 — each instance of Prowess triggers separately when its bearer’s
/// controller casts a noncreature spell.
/// </summary>
public static class ProwessFactory
{
    internal const string Keyword = "Prowess";

    private static readonly QuantityDef.Fixed One = new(1);
    private static readonly EffectDef.ModifyPt Bonus =
        new(new Affected.ThisObject(), One, One, DurationDef.UntilEndOfTurn);

    public static TriggeredAbility Build(Permanent source, ContinuousEffectsService effects)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(effects);
        source.ActiveEffects ??= effects;
        return Build(source, source.Controller!, effects, restored: null);
    }

    internal static TriggeredAbility Build(Permanent source, Player controller) => Build(source, controller, restored: null);

    internal static TriggeredAbility Build(Permanent source, Player controller, TriggerIdentity? restored) =>
        Build(source, controller, controller.Game?.Services.Effects ?? source.ActiveEffects, restored);

    private static TriggeredAbility Build(Permanent source, Player controller, ContinuousEffectsService? effects, TriggerIdentity? restored)
    {
        var trigger = new TriggeredAbility(
            restored, source,
            controller,
            Triggers.OnNonCreatureSpellCastByController(controller),
            // CR 400.7, 611.2c. The firing names the original object and
            // ModifyPt registers the bonus in that object's current game.
            effects: [new Effect("prowess +1/+1 until end of turn", static rc => Bonus.Resolve(new EffectContext(rc, null)))],
            activeZones: [ZoneType.Battlefield])
        {
            KeywordName = Keyword,
            Program = TriggerProgram.OfKeyword(Keyword),
        };
        if (effects is not null) BoundServices.AddOrUpdate(trigger, effects);
        return trigger;
    }

    /// <summary>The layers service a factory or game built each trigger against.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TriggeredAbility, ContinuousEffectsService> BoundServices = new();

    /// <summary>#4148 — a simulated copy's prowess trigger pumps on the copy's layers service.</summary>
    internal static void CarryOver(TriggeredAbility original, TriggeredAbility copy, Majik.Core.Simulation.SimRebinder rebinder)
    {
        if (BoundServices.TryGetValue(original, out var bound))
            BoundServices.AddOrUpdate(copy, (ContinuousEffectsService)rebinder.Rebind(bound)!);
    }

    /// <summary>Whether this trigger was built against this game's layers service (#3871).</summary>
    public static bool PumpsOn(TriggeredAbility trigger, ContinuousEffectsService effects) =>
        BoundServices.TryGetValue(trigger, out var bound) && ReferenceEquals(bound, effects);
}
