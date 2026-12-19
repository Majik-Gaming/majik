using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Primitives;

namespace Majik.TestSupport;

/// <summary>Exercises the typed operand through a real trigger and an observable life change.</summary>
public static class CastSpellPowerProbe
{
    public static void Attach(Permanent bearer, Player controller, bool drawFirst = false)
    {
        EffectDef effect = new GainPower();
        if (drawFirst)
            effect = new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.Draw(new QuantityDef.Fixed(1)),
                new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.GainLife(new QuantityDef.Fixed(1)), effect))));
        var frame = new TriggeredAbilityDef(
            new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Creature)), effect);
        bearer.AddAbility(frame.Build(bearer, controller));
    }

    public static void UseHandSize(Permanent spell) =>
        spell.DefinePowerToughness(new CharacteristicPowerToughness(static c => c.You.Zones.Hand.Count));

    private sealed record GainPower : EffectDef
    {
        internal override bool ReadsCastSpellPower => true;

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.Resolution.TriggeringCastSpellPower is { } power && power > 0)
                Fx.GainLife(context.Controller, power);
            return ValueTask.CompletedTask;
        }
    }
}
