using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The two sentences are one instruction with different forms (CR 601.2c, 608.2c).
/// References in the second sentence use the same subject, except when it gives new target words.</summary>
internal static class KickedReplacements
{
    private const string IfValue = " if its mana value is ";
    private const string OrLess = " or less";
    private const string Bounce = "return target creature or planeswalker you don't control to its owner's hand";
    private const string Bottom = "put that permanent on the bottom of its owner's library";
    private const string Group = "creatures target player controls";
    private const string GroupReference = "those creatures";
    private const string Choose = "choose ";
    private const string ExileChosen = ". Exile the chosen creature, then its controller gains life equal to its mana value";

    internal static SpellDef? Read(string first, string rest, CardEntity face, KickedWording wording) =>
        ReadManaValue(first, rest, face, wording)
        ?? ReadGroup(first, rest, face, wording)
        ?? ReadDoubledDamage(first, rest, face, wording)
        ?? ReadDestinations(first, rest, wording)
        ?? ReadChosen(first, rest, face, wording)
        ?? ReadMill(first, rest, face, wording);

    private static SpellDef Both(SpellDef first, SpellDef second, KickedWording wording) =>
        new(first.Targets, first.Effect, second, wording);

    private static SpellDef? ReadManaValue(string first, string rest, CardEntity face, KickedWording wording)
    {
        const string destroy = "destroy target artifact";
        const string destroyThat = "destroy that artifact";
        const string counter = "counter target spell";
        const string counterThat = "counter that spell";
        if (Bound(first, destroy) is not null && Bound(rest, destroyThat) is not null
            && ReadDestroy(first) is { } removal && ReadDestroy(destroy + rest[destroyThat.Length..]) is { } kicked)
            return Both(removal, kicked, wording);
        if (Bound(first, counter) is { } plain && Bound(rest, counterThat) is { } paid)
            return Both(Counter(plain), Counter(paid), wording);
        return null;

        SpellDef? ReadDestroy(string text) =>
            OneLineSpell.Read(text.Replace(IfValue, DestroyEffectFamily.IfManaValue, StringComparison.Ordinal), face)?.Spell;

        static SpellDef Counter(int max) => new(Seq.Of(StackTargetPhrase.ReadSpell("target spell")!),
            new EffectDef.Conditional(new ConditionDef.TargetIs(0, ObjectFilter.SpellManaValueAtMost(max)), new EffectDef.CounterSpell(0)));

        static int? Bound(string text, string subject)
        {
            var prefix = subject + IfValue;
            return text.StartsWith(prefix, StringComparison.Ordinal)
                && text.EndsWith(OrLess, StringComparison.Ordinal)
                && int.TryParse(text.AsSpan(prefix.Length, text.Length - prefix.Length - OrLess.Length),
                    NumberStyles.None, CultureInfo.InvariantCulture, out var max) ? max : null;
        }
    }

    private static SpellDef? ReadGroup(string first, string rest, CardEntity face, KickedWording wording)
    {
        if (first.StartsWith(Group + " get ", StringComparison.Ordinal)
            && rest.StartsWith(GroupReference + " get ", StringComparison.Ordinal)
            && Pump(first[Group.Length..]) is { } plain && Pump(rest[GroupReference.Length..]) is { } kicked)
            return Both(plain, kicked, wording);
        if (first == "target creature phases out" && rest == "each creature target player controls phases out")
            return Both(new SpellDef(Seq.Of(TargetSpec.CreaturePermanent), new EffectDef.PhaseOut(new Affected.Target(0))),
                new SpellDef(Seq.Of(TargetSpec.Player()), new EffectDef.PhaseOut(CreaturesOfPlayer(distributive: true))), wording);
        return null;

        SpellDef? Pump(string verb)
        {
            var phrase = new Phrase("creatures you control" + verb, face);
            var grammar = Grammar.Engine.Start(face);
            return TurnChangeRows.Read(phrase, grammar) is EffectDef.ModifyPt { Who: Affected.Each } change
                ? new SpellDef(Seq.Of(TargetSpec.Player()), change.ChangeAbout(CreaturesOfPlayer(distributive: false))) : null;
        }

        static Affected.ControlledByTarget CreaturesOfPlayer(bool distributive) => new(
            new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl), distributive), 0);
    }

    // CR 107.3a, 608.2c: keep the announced X and the single target; the paid instruction doubles only the damage.
    private static SpellDef? ReadDoubledDamage(string first, string rest, CardEntity face, KickedWording wording)
    {
        if (rest != "it deals twice X damage to that permanent"
            || !SpellLineFamily.AnnouncesX(face)
            || OneLineSpell.Read(first, face) is not { Spell: { Targets: [var target],
                Effect: EffectDef.DealDamage { Recipient: Affected.Target { Slot: 0 }, Amount: QuantityDef.X } } plain }
            || target.Filter is not ZoneSelector { Zone: Zones.ZoneType.Battlefield }) return null;

        return Both(plain, new SpellDef(plain.Targets,
            new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Scaled(QuantityDef.AnnouncedX, 2))), wording);
    }

    private static SpellDef? ReadDestinations(string first, string rest, KickedWording wording)
    {
        if (first != Bounce || rest != Bottom) return null;
        var targets = Seq.Of(TargetSpec.CreatureOrPlaneswalkerYouDontControl);
        return Both(new SpellDef(targets, new EffectDef.ReturnToOwnersHand(new Affected.Target(0))),
            new SpellDef(targets, new EffectDef.PutIntoLibrary(new Affected.Target(0), LibraryPlace.Bottom)), wording);
    }

    private static SpellDef? ReadChosen(string first, string rest, CardEntity face, KickedWording wording)
    {
        if (wording != KickedWording.InsteadBefore || !first.StartsWith(Choose, StringComparison.Ordinal)
            || !rest.StartsWith(Choose, StringComparison.Ordinal) || !rest.EndsWith(ExileChosen, StringComparison.Ordinal))
            return null;

        const string creature = "target creature";
        if (rest[Choose.Length..^ExileChosen.Length] != creature
            || !first.StartsWith(Choose + creature + " with mana value ", StringComparison.Ordinal)
            || !first.EndsWith(OrLess, StringComparison.Ordinal)
            || OneLineSpell.Read("exile " + first[Choose.Length..], face) is not
                { Spell: { Targets: [var narrow], Effect: EffectDef.Exile removal } }) return null;
        var effect = new EffectDef.ThenForTargetController(0, removal,
            new EffectDef.GainLife(new QuantityDef.TargetPermanentManaValue(0)));
        return Both(new SpellDef(Seq.Of(narrow), effect), new SpellDef(Seq.Of(TargetSpec.CreaturePermanent), effect), wording);
    }

    private static SpellDef? ReadMill(string first, string rest, CardEntity face, KickedWording wording)
    {
        if (rest != "each opponent mills half their library, rounded up") return null;
        var grammar = Grammar.Engine.Start(face);
        return MillEffectFamily.ReadNamed(first, grammar) is { Who: Drawers.Each { Group: DamagedPlayers.Opponents },
                Count: QuantityDef.Fixed } plain
            ? Both(new SpellDef(default, plain), new SpellDef(default, EffectDef.Mill.OpponentsHalfLibrary()), wording)
            : null;
    }
}
