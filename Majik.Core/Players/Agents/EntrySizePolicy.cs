using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>The bots' question about a creature whose own text counts its size: the size it would have as it enters
/// (CR 604.3, 614.12), with itself on the battlefield and gone from the zone it leaves. In hand Plague Rats is 0/0 and
/// Death's Shadow 13/13; neither is what it enters with. Not a rule of the game: a cast that is held stays legal.</summary>
internal static class EntrySizePolicy
{
    /// <summary>The size <paramref name="card"/> would enter with under <paramref name="self"/>. Null for a card whose own
    /// text does not count it, or whose payment decides it: its size in hand stands.</summary>
    internal static (int Power, int Toughness)? SizeAsItEnters(ICard card, Player self)
    {
        if (card is not Permanent { IsFaceDown: false, Definition.Faces: [{ EntryStatics.CountsItsSize: true } face, ..] }
            || card.IsPresentOnBattlefield || !CurrentCharacteristics.HasType(card, CardType.Creature)
            || ManaCost.Parse(card.ManaCost ?? "").HasX) return null;
        foreach (var ability in face.Abilities)
            if (ability is OwnEntryCountersDef) return null;
        var entry = EntryCounters.Preview(new ZoneMoveIntent(card, card.Zone, ZoneType.Battlefield, self));
        return LegacyBoard.EntryCharacteristics(entry, CharacteristicSet.Power | CharacteristicSet.Toughness) is { } row
            ? (row.Power ?? 0, row.Toughness ?? 0) : null;
    }

    /// <summary>Whether <paramref name="card"/> would enter with toughness 0 or less because of its own text and die at once
    /// (CR 704.5f). One that does something as it enters is not judged.</summary>
    internal static bool DiesAsItEnters(ICard card, Player self)
    {
        if (card is not Permanent { Definition.Faces: [{ EntryStatics: { CountsItsSize: true } statics } face, ..] } entrant
            // A size in hand that nothing of its own lowers on the battlefield is enough.
            || entrant.GetEffectiveToughness() > 0 && !statics.LowersToughness) return false;
        foreach (var ability in face.Abilities)
            if (ability is TriggeredAbilityDef { When: TriggerDef.EntersSelf }) return false;
        return SizeAsItEnters(card, self) is { Toughness: <= 0 };
    }

    /// <summary>Whether crewing would end the Vehicle: it becomes a creature with its printed size (CR 301.7a, 702.122a),
    /// which its own text lowers to nothing. Until then it has no size to read (CR 208.3).</summary>
    internal static bool DiesOfItsCrew(IActivatedAbility ability)
    {
        if (ability is not ActivatedAbility
            {
                Definition: ActivatedAbilityDef { Effect: EffectDef.BecomeCrewed },
                Source: Permanent { Definition.Faces: [{ EntryStatics: { LowersToughness: true } statics, Printed.Toughness: { } printed }] } vehicle,
            } || vehicle.IsEffectivelyCreature() || vehicle.Controller is not { } you) return false;
        var toughness = printed + vehicle.Counters.Count(CounterType.PlusOnePlusOne) - vehicle.Counters.Count(CounterType.MinusOneMinusOne);
        var scope = new LiveScope(vehicle, you, you.Game?.Services.Effects);
        foreach (var own in statics.Abilities)
        {
            if (own.Effect.Affects is not SourceSelector || !LiveDefinition.Picks(own.Effect.Affects, scope, vehicle)) continue;
            foreach (var part in own.Effect.Parts)
                if (part is LayerPart.PtModify { Delta.Toughness: { } change }) toughness += LiveDefinition.Evaluate(change, scope);
        }
        return toughness <= 0;
    }
}
