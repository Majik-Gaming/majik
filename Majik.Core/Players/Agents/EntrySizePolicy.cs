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

/// <summary>The bots' questions about a creature as it would enter. For one whose own text counts its size: the size it would have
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

    /// <summary>Whether <paramref name="card"/> is cast first and <paramref name="land"/> waits in the hand: it enters alive
    /// now and would not once the land has left the hand its size counts, or its entry asks for an opponent with more
    /// lands and the land would leave none.</summary>
    internal static bool NeedsTheLandInHand(ICard card, ICard land, Player self) =>
        land.Zone == ZoneType.Hand && (EntryAsksBeforeTheLand(card, self)
            || LandPlayPreference.NeedsManaBeforeReturn(card, land, self)
            || ToughnessPerCardInHand(card) is > 0 and var share
            && SizeAsItEnters(card, self) is { Toughness: > 0 and var toughness } && toughness <= share);

    // CR 603.4: the entry asks as the creature enters and again as the ability resolves.
    private static bool EntryAsksBeforeTheLand(ICard card, Player self)
    {
        if (card is not Permanent { IsFaceDown: false, Definition.Faces: [var face, ..] }) return false;
        for (var i = 0; i < face.Abilities.Count; i++)
            if (face.Abilities[i] is TriggeredAbilityDef { When: TriggerDef.EntersSelf, If: ConditionDef.AnOpponentControlsMoreLands })
                return ConditionDef.AnOpponentControlsMoreLands.Of(self) && !ConditionDef.AnOpponentControlsMoreLands.Of(self, 1);
        return false;
    }

    /// <summary>Whether playing <paramref name="land"/> from the hand would end a creature of <paramref name="self"/> whose size
    /// counts that hand (CR 604.3, 704.5f-g). The board is read as it is with the land on it.</summary>
    internal static bool EndsACreature(ICard land, Player self)
    {
        if (land.Zone != ZoneType.Hand || self.Game is not { } game) return false;
        CharacteristicsView? after = null;
        foreach (var held in self.Zones.Battlefield.CardsView)
        {
            if (held is not Permanent permanent || ToughnessPerCardInHand(permanent) is not (> 0 and var share)
                || !permanent.IsEffectivelyCreature()) continue;
            var left = permanent.GetEffectiveToughness() - permanent.MarkedDamage;
            if (left <= 0 || left > share) continue;
            after ??= LegacyBoard.CaptureAfter(game, new ZoneMoveIntent(land, ZoneType.Hand, ZoneType.Battlefield, self)).Compute();
            if ((after[permanent.Ref].Toughness ?? 0) <= permanent.MarkedDamage) return true;
        }
        return false;
    }

    // What one card of its controller's hand adds to the toughness its text defines ("equal to twice the number of ...").
    private static int ToughnessPerCardInHand(ICard card)
    {
        if (card is not Permanent { IsFaceDown: false, Definition.Faces: [{ EntryStatics.CountsItsSize: true } face, ..] }) return 0;
        foreach (var ability in face.Abilities)
            if (ability is CountedPowerToughnessDef { Toughness: { } toughness }) return Share(toughness);
        return 0;

        static int Share(Quantity quantity) => quantity switch
        {
            Quantity.CountOf { Selector: ZoneSelector { Zone: ZoneType.Hand } } => 1,
            Quantity.Product(var a, var times) => Share(a) * times,
            Quantity.Negated(var a) => -Share(a),
            Quantity.Sum(var a, var b) => Share(a) + Share(b),
            _ => 0,
        };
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
