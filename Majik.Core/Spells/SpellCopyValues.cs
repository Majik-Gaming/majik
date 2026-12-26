using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.CardData.Adventures;
using Majik.Core.CardData.MDFCs;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Spells;

/// <summary>CR 608.2h, 707.2, 707.10. The copiable part of a named cast's stack face.
/// The spell already owns its program, targets, divisions and paid choices.</summary>
internal sealed record SpellCopyValues(
    bool FaceDown, ManaCost ManaValueBasis, bool Snow, ICardObservation? Appearance,
    CopyEffects.Snapshot? Permanent, SpellCopyValues.CardFace? Face) : ICardObservation
{
    internal sealed record CardFace(
        string Name, ObjectCharacteristics Values, CardDefinition? Print, SpellFace? Announced,
        SplitCardSpec? Split, AdventureSpec? Adventure, MdfcFace? ModalBack, bool ModalBackUp,
        Card.OffBattlefieldCharacteristics? OffBattlefield);

    internal static SpellCopyValues Capture(Spell spell, ICardObservation? previousAppearance = null)
    {
        var card = spell.Card;
        var permanent = PermanentOf(card);
        var basis = SpellCopier.ManaValueBasisOfCopy(spell);
        // A face-down spell's copy has an anonymous face. Retain neither the
        // real print nor a private look at it (CR 707.2, 708.2).
        if (card is Permanent { IsFaceDown: true })
            return new(true, basis, false, null, permanent, null);

        var physical = card as Card;
        var selected = physical?.SelectedPrint;
        var values = permanent?.Spec.Values ?? new ObjectCharacteristics
        {
            Names = CardNames.Current(card),
            ManaCost = card.ManaCost,
            Types = CurrentCharacteristics.Types(card).ToImmutableHashSet(),
            Subtypes = CurrentCharacteristics.Subtypes(card).ToImmutableHashSet(),
            Supertypes = card.Supertypes.ToImmutableHashSet(),
            Colors = CardColors.GetColors(card).ToImmutableHashSet(),
            Abilities = [.. card.Abilities.OfType<KeywordAbility>().Select(keyword =>
                AbilityInstance.Printed(new AbilityDef.Keyword(keyword.Keyword) { Value = keyword.Arg }))],
        };
        var appearance = spell.Controller.Game?.ObserveCard?.Invoke(card, ZoneType.Stack) ?? previousAppearance;
        return new(false, basis, Mana.ManaUnit.IsSnowSource(card), appearance, permanent,
            new(card.Name, values, selected?.Definition, physical?.CastFace, physical?.SplitSpec,
                physical?.AdventureSpec, (physical?.BackFaceOf ?? physical)?.MdfcState?.CastableBackFace,
                physical?.MdfcState?.IsBackFace == true,
                physical?.CastFace is null ? physical?.CaptureOffBattlefieldCharacteristics() : null));
    }

    internal static CopyEffects.Snapshot? PermanentOf(ICard card) =>
        card is Permanent permanent
        && !CurrentCharacteristics.HasType(card, CardType.Instant)
        && !CurrentCharacteristics.HasType(card, CardType.Sorcery)
            ? CopyEffects.CopiableValuesOf(permanent) : null;

    /// <summary>CR 112.2, 707.10. A cardless rules copy needs its own rules-facing
    /// characteristics even while the physical card is being used for another spell.</summary>
    internal Card BuildCard(Spell original, Player controller)
    {
        var face = Face ?? throw new InvalidOperationException("A face-down copy uses the anonymous spell.");
        var values = face.Values;
        Card card;
        if (Permanent is null)
        {
            card = new CopyCard(face);
        }
        else if (values.Types.Contains(CardType.Creature))
        {
            var creature = new Creature(face.Name, values.ManaCost, values.Power ?? 0, values.Toughness ?? 0,
                values.Supertypes, values.Subtypes);
            foreach (var type in values.Types)
                if (type != CardType.Creature) creature.AddCardType(type);
            card = creature;
        }
        else
        {
            card = new CopyPermanent(face);
        }
        card.Zone = ZoneType.Stack;
        if (face.OffBattlefield is { } off)
            card.SetOffBattlefieldCharacteristics(off.Types.IsEmpty ? null : off.Types,
                off.Subtypes.IsEmpty ? null : off.Subtypes, off.Power, off.Toughness);
        card.SetOwner(controller);
        card.SetController(controller);
        card.PrintedDefinition = face.Print;
        if (face.Split is { } split) card.SetSplitCard(split);
        card.SetCastFace(face.Announced);
        card.SetTokenColors([.. values.Colors]);
        card.AdventureSpec = face.Adventure;
        if (face.ModalBack is { } back)
        {
            var state = new MdfcState(face.Name, back.Name, back, backFaceCharacteristics: null);
            if (face.ModalBackUp) state.TurnBackFaceUpToEnter();
            card.MdfcState = state;
        }
        foreach (var ability in values.Abilities)
            if (ability.Def is AbilityDef.Keyword keyword)
                card.AddAbility(new KeywordAbility(keyword.Name, card, controller, keyword.Value));
        if (card is Permanent permanent)
        {
            if (values.Power is { } power && values.Toughness is { } toughness)
                permanent.SetPrintedPowerToughness(power, toughness);
            if (Permanent?.Spec.DefinedPowerToughness is { } definesSize)
                permanent.DefinePowerToughness(definesSize);
        }
        // Legacy requests and bodies can read these paid decisions through the
        // source card. Give them the named spell's decisions (CR 707.10).
        if (original.WasKicked)
        {
            card.SetWasKicked(true);
            card.SetTimesKicked(original.TimesKicked);
        }
        if (original.GiftRecipient is not null) card.SetHasGiftPromised(true);
        return card;
    }

    internal SpellCopyValues Restore(SimRebinder rebinder) => this with
    {
        Appearance = (ICardObservation?)rebinder.Rebind(Appearance),
        Permanent = (CopyEffects.Snapshot?)rebinder.Rebind(Permanent),
        Face = (CardFace?)rebinder.Rebind(Face),
    };

    // They live only under a stack spell and use the existing no-zone card
    // rebinding path, with card and seat identities local to each fork.
    private sealed class CopyCard : Card
    {
        internal CopyCard(CardFace face) : base(face.Name, face.Values.ManaCost, face.Values.Types,
            face.Values.Supertypes, face.Values.Subtypes) { }

        private CopyCard(CopyCard source) : base(source) { }
        internal override Card CloneForSim() => new CopyCard(this);
    }

    private sealed class CopyPermanent : Permanent
    {
        internal CopyPermanent(CardFace face) : base(face.Name, face.Values.ManaCost, face.Values.Types,
            face.Values.Supertypes, face.Values.Subtypes) { }

        private CopyPermanent(CopyPermanent source) : base(source) { }
        internal override Card CloneForSim() => new CopyPermanent(this);
    }
}
