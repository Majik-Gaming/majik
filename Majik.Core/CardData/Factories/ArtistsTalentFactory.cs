using Majik.Core.Abilities;
using Majik.Core.CardData.Classes;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.Core.Primitives;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Artist's Talent (Bloomburrow, {1}{R}).
///
/// Enchantment — Class {1}{R}. Oracle text (verified vs Scryfall):
///   "(Gain the next level as a sorcery to add its ability.)
///    Whenever you cast a noncreature spell, you may discard a card. If you
///      do, draw a card.
///    {2}{R}: Level 2
///    Noncreature spells you cast cost {1} less to cast.
///    {2}{R}: Level 3
///    If a source you control would deal noncombat damage to an opponent or
///      a permanent an opponent controls, it deals that much damage plus 2
///      instead."
///
/// ## Implementation (full Class leveling — CR 717)
/// Mirrors <see cref="StormchasersTalentFactory"/> (the same Enchantment —
/// Class shell + <see cref="ClassState"/> side-table + sorcery-speed
/// level-up activated abilities), with Artist's Talent's three abilities:
///
/// - <b>Level 1 — rummage cast trigger</b> (CR 603.2): a
///   <see cref="TriggeredAbility"/> filtered to noncreature spells cast by
///   the controller (<see cref="Triggers.OnNonCreatureSpellCastByController"/>).
///   "You may discard a card. If you do, draw a card." The "may" is asked as
///   the trigger resolves (CR 603.5; <see cref="OptionalTriggerBinder"/>), and
///   the controller then chooses the card (CR 701.9a;
///   <see cref="DiscardChoice"/>). The discard happens first, then the
///   conditional draw (CR 121.1) — with no card to discard the "if you do"
///   guard fails and no card is drawn. This is a Level-1 ability so it is unconditional (no level gate — a Class enters
///   at level 1 with its level-1 ability active, CR 717.2).
///
/// - <b>Level 2 — cost reduction static</b> (CR 601.2f): the printed line
///   "Noncreature spells you cast cost {1} less to cast." as the same
///   <see cref="CostModifierAbility"/> every filtered reducer uses, in the
///   level 2 section of the Class (<see cref="SectionGate"/>, CR 717.2a): the
///   permanent has it only at level 2 or more, so it is read from the Class's
///   own level, and "you" is its current controller (CR 109.5).
///
/// - <b>Level 3 — damage-increase replacement</b> (CR 614): a
///   <see cref="DamageIncreaseReplacement"/> (+2) registered against the
///   supplied <see cref="ReplacementBus"/>, gated on level &gt;= 3 AND
///   noncombat damage (<see cref="DamageIntent.IsCombatDamage"/> == false)
///   from a source the controller controls to an opponent or an opponent's
///   permanent. The source / target predicate is shared with Angrath's
///   Marauders (<see cref="AngrathsMaraudersFactory.SourceControlledBy"/> /
///   <see cref="AngrathsMaraudersFactory.TargetIsOpponentOrTheirPermanent"/>)
///   — same "a source you control … to an opponent or a permanent an
///   opponent controls" wording, only Artist's Talent adds the noncombat
///   gate and uses +2 instead of doubling.
///
/// ## Deferred (v1 gaps — shared with the Class family)
/// - <b>CR 616 replacement ordering</b>: registration order wins when the
///   +2 stacks with other damage modifiers (Furnace of Rath, etc.) — same
///   deferral as the whole <see cref="DamageDoubleReplacement"/> family.
/// </summary>
[CardName("Artist's Talent")]
public static class ArtistsTalentFactory
{
    public const string CardName = "Artist's Talent";
    public const string PrintedManaCost = "{1}{R}";
    public const string Level2Cost = "{2}{R}";
    public const string Level3Cost = "{2}{R}";
    public const int DamageBonus = 2;

    private static readonly CostModifierDef Level2Reduction =
        CostModifierFamily.ReadPrinted(3, "Noncreature spells you cast cost {1} less to cast.");

    /// <summary>
    /// Construct Artist's Talent with no live TriggerManager / EventBus /
    /// ReplacementBus wiring. The Level-1 rummage trigger + the two level-up
    /// activated abilities + the Level-2 cost-reduction static are all
    /// attached to the card for shape inspection. The Level-3 damage
    /// replacement needs a <see cref="ReplacementBus"/> — register it via
    /// <see cref="RegisterLevelThreeDamage"/> in the live game wiring.
    /// </summary>
    public static Enchantment Create(Player owner) =>
        Create(owner, triggers: null, eventBus: null);

    /// <summary>
    /// Construct Artist's Talent with optional runtime services. When
    /// <paramref name="triggers"/> is supplied the Level-1 rummage trigger
    /// is registered for bus-driven firing. When <paramref name="eventBus"/>
    /// is supplied, level-up resolutions publish
    /// <see cref="ClassLevelUpEvent"/>.
    /// </summary>
    public static Enchantment Create(
        Player owner,
        TriggerManager? triggers,
        IEventBus? eventBus = null)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Enchantment(
            name: CardName,
            manaCost: PrintedManaCost,
            subtypes: new[] { CardSubtype.Class });
        Permanent abilitySource = card;

        card.SetOwner(owner);
        card.SetController(owner);

        // ----------------------------------------------------------------
        // Class state binder (CR 717). MaxLevel=3, per-level costs both
        // {2}{R}.
        // ----------------------------------------------------------------
        var classState = new ClassState(
            maxLevel: 3,
            levelUpCosts: new[]
            {
                ManaCost.Parse(Level2Cost),
                ManaCost.Parse(Level3Cost),
            });

        if (eventBus != null)
        {
            classState.OnLevelUp = (from, to) =>
                eventBus.Publish(new ClassLevelUpEvent(abilitySource, abilitySource.Controller ?? owner, from, to));
        }

        card.AttachClassState(classState);

        // ----------------------------------------------------------------
        // Level 1 — "Whenever you cast a noncreature spell, you may discard
        // a card. If you do, draw a card." (CR 603.2 — active from level 1,
        // no level gate.)
        // ----------------------------------------------------------------
        var rummageEffect = new Effect(
            $"{CardName}: Level 1 — you may discard a card; if you do, draw a card",
            async rc =>
            {
                var controller = rc.You(abilitySource);

                // CR 701.9a — the player chooses the card. The "may" was asked
                // as the trigger began to resolve (CR 603.5).
                var discarded = await DiscardChoice.DiscardAsync(rc, controller, 1).ConfigureAwait(false);
                if (discarded.Count == 0) return;

                // CR 121.1 — "If you do, draw a card."
                await Fx.DrawCardsAsync(controller, 1, rc).ConfigureAwait(false);
            });

        var rummageTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnNonCreatureSpellCastByController(owner),
            effects: new IEffect[] { rummageEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(rummageTrigger);
        triggers?.RegisterTriggeredAbility(rummageTrigger);

        // ----------------------------------------------------------------
        // Level-up activated abilities — CR 717.2a (sequential), sorcery
        // speed (CR 717.2a). Mirrors StormchasersTalentFactory.
        // ----------------------------------------------------------------
        card.AddAbility(ClassLevelUp.Ability(card, owner, classState, 2, CardName));
        card.AddAbility(ClassLevelUp.Ability(card, owner, classState, 3, CardName));

        // ----------------------------------------------------------------
        // Level 2 — "Noncreature spells you cast cost {1} less to cast."
        // (CR 601.2f, 717.2a) Printed under the level 2 bar.
        // ----------------------------------------------------------------
        new FrameBuildContext(card, faceOrdinal: 0)
            .AddSection(SectionGate.AtLevel(2), Seq.Of<FrameDef>(Level2Reduction));

        return card;
    }

    /// <summary>
    /// Register the Level-3 damage-increase replacement (CR 614) against
    /// <paramref name="replacements"/>. "If a source you control would deal
    /// noncombat damage to an opponent or a permanent an opponent controls,
    /// it deals that much damage plus 2 instead." Gated on:
    ///   1. Artist's Talent is on the battlefield AND at level &gt;= 3.
    ///   2. The damage is NONCOMBAT (<see cref="DamageIntent.IsCombatDamage"/>
    ///      == false).
    ///   3. <see cref="DamageIntent.Source"/> is controlled by the Class's
    ///      current controller.
    ///   4. The target is an opponent or a permanent an opponent controls.
    /// Predicates (3) + (4) are shared with Angrath's Marauders' identical
    /// "a source you control … to an opponent or their permanent" wording.
    /// Controller read live so control-change effects repoint the clause.
    /// </summary>
    public static void RegisterLevelThreeDamage(
        Permanent card, ClassState classState, ReplacementBus replacements)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(classState);
        ArgumentNullException.ThrowIfNull(replacements);

        replacements.Register<DamageIntent>(new DamageIncreaseReplacement(
            predicate: intent =>
                card.Zone == ZoneType.Battlefield
                && classState.CurrentLevel >= 3
                && !intent.IsCombatDamage
                && AngrathsMaraudersFactory.SourceControlledBy(intent, card.Controller)
                && AngrathsMaraudersFactory.TargetIsOpponentOrTheirPermanent(intent, card.Controller),
            bonus: DamageBonus, source: card));
    }
}
