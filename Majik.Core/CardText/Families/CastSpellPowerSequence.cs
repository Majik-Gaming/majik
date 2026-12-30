using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Resolution checks referring to the creature spell whose cast triggered this ability (CR 603.2, 608.2c, 608.2h).</summary>
internal static class CastSpellPowerSequence
{
    private const string NextCheck = ". If that spell's power is ";
    private const string Opponents = " to each opponent";
    private const string WithPower = "with power ";

    internal static bool CanRead(TriggerDef when) => when is TriggerDef.SpellCast
        { Who: TriggerPlayer.You, Spell: CostSpellFilter.Type { Value: CardType.Creature }, ManaValue: null };

    internal static bool MayRead(string text) => text.Contains(NextCheck, StringComparison.Ordinal);

    internal static EffectDef.Sequence? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        var first = text.IndexOf(NextCheck, StringComparison.Ordinal);
        if (first < 0) return null;
        var next = text.IndexOf(NextCheck, first + NextCheck.Length, StringComparison.Ordinal);
        if (next < 0) return null;

        var counter = session.Read<EffectDef.PutCounters>(NodeKind.Effect, phrase with { Text = text[..first] });
        if (counter is not { Who: Affected.ThisObject { PrintedReference: { } self } }
            || !SelfReference.IsWholeReference(self, phrase.Card) || session.Targets.Count != 0) return null;
        var draw = ReadCheck(text[(first + NextCheck.Length)..next]);
        var damage = ReadCheck(text[(next + NextCheck.Length)..]);
        if (draw is not { } drawStep || damage is not { } damageStep
            || session.Read<EffectDef.Draw>(NodeKind.Effect, phrase with { Text = drawStep.Effect }) is not { } drawOne
            || damageStep.Effect != DamageWords(self)) return null;
        var sequence = new EffectDef.Sequence(Seq.Of<EffectDef>(counter, new EffectDef.IfCastSpellPower(drawStep.Bound, drawOne),
            new EffectDef.IfCastSpellPower(damageStep.Bound,
                new EffectDef.DealDamage(DamagedPlayers.Opponents, new QuantityDef.SourcePower(self)))));
        return Render(sequence, session) == text ? sequence : null;
    }

    private static (ObjectFilter.PowerCompared Bound, string Effect)? ReadCheck(string text)
    {
        var comma = text.IndexOf(", ", StringComparison.Ordinal);
        return comma > 0 && PermanentPhrase.ReadPower(WithPower + text[..comma]) is ObjectFilter.PowerCompared { AtLeast: true } bound
            ? (bound, text[(comma + 2)..])
            : null;
    }

    private static string DamageWords(string self) => $"{self} deals damage equal to {self}'s power{Opponents}";

    internal static bool IsSequence(EffectDef effect) => Shape(effect) is not null;

    internal static string? Render(EffectDef effect, IRenderer renderer)
    {
        if (Shape(effect) is not { } shape) return null;
        return renderer.Render(NodeKind.Effect, shape.Counter)
            + NextCheck + BoundWords(shape.DrawBound) + ", " + renderer.Render(NodeKind.Effect, shape.Draw)
            + NextCheck + BoundWords(shape.DamageBound) + ", " + DamageWords(shape.Self);
    }

    private static string BoundWords(ObjectFilter.PowerCompared bound) => PermanentPhrase.PowerWords(bound)[WithPower.Length..];

    private static (EffectDef.PutCounters Counter, EffectDef.Draw Draw, ObjectFilter.PowerCompared DrawBound,
        ObjectFilter.PowerCompared DamageBound, string Self)? Shape(EffectDef effect)
    {
        if (effect is not EffectDef.Sequence
            {
                Steps:
                [
                    EffectDef.PutCounters { Who: Affected.ThisObject { PrintedReference: { } self } } counter,
                    EffectDef.IfCastSpellPower { Bound: { AtLeast: true, Value: >= 0 } drawBound,
                        Then: EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } } draw },
                    EffectDef.IfCastSpellPower { Bound: { AtLeast: true, Value: >= 0 } damageBound,
                        Then: EffectDef.DealDamage { Recipient: null, Players: DamagedPlayers.Opponents,
                            Amount: QuantityDef.SourcePower amount } },
                ],
            } || counter.Counter != CounterType.PlusOnePlusOne || PutCountersEffectFamily.Number(counter.Count, counter.Counter.Name) is null
                || amount.PrintedReference != self) return null;
        return (counter, draw, drawBound, damageBound, self);
    }
}
