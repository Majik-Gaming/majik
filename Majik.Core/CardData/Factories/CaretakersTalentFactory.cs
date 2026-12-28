using Majik.Core.Abilities;
using Majik.Core.CardData.Classes;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Caretaker's Talent (Bloomburrow, {2}{W}).
///
/// Enchantment — Class {2}{W}. Oracle text (verified against Scryfall):
///   "(Gain the next level as a sorcery to add its ability.)
///    Whenever one or more tokens you control enter, draw a card. This
///      ability triggers only once each turn.
///    {W}: Level 2
///    When this Class becomes level 2, create a token that's a copy of
///      target token you control.
///    {3}{W}: Level 3
///    Creature tokens you control get +2/+2."
///
/// ## Implementation (full Class leveling — CR 717)
/// Mirrors <see cref="ArtistsTalentFactory"/> / <see cref="BanditsTalentFactory"/>
/// (the Enchantment — Class shell + <see cref="ClassState"/> side-table +
/// sorcery-speed level-up activated abilities), with Caretaker's Talent's
/// three abilities:
///
/// - <b>Level 1 — token-ETB draw, once each turn</b> (CR 603.1 / 603.2c):
///   a <see cref="TriggeredAbility"/> over <see cref="CardMovedEvent"/> that
///   fires when a token (<see cref="Permanent.IsToken"/> — the same probe
///   <see cref="AnointerPriestFactory"/> uses) the controller controls enters
///   the battlefield. "This ability triggers only once each turn" is
///   <see cref="TriggeredAbility.OnceEachTurnLine"/>. Level-1
///   abilities are unconditional (a Class enters at level 1 with its level-1
///   ability active, CR 717.2).
///
/// - <b>Level 2 — "becomes level 2" copy-token trigger</b> (CR 717.3 /
///   CR 706): a <see cref="TriggeredAbility"/> over <see cref="ClassLevelUpEvent"/>
///   filtered to THIS Class advancing to level 2. "Create a token that's a
///   copy of target token you control" is a true target (CR 115.1): a 1..1
///   <see cref="TargetRequest"/> over the controller's tokens routes
///   the choice through the shared prod targeting seam, exactly like
///   Esika's Chariot's attack copy-trigger (whose
///   resolution helper this reuses verbatim). The level-2 activated ability
///   only advances the level; the becomes-level-2 trigger fires off the
///   <see cref="ClassState.OnLevelUp"/> hook's published event.
///
/// - <b>Level 3 — creature-token anthem</b> (CR 613.7c): "Creature tokens you
///   control get +2/+2." A <see cref="Majik.Core.Effects.PtEffects.Lord"/> with
///   <c>matchingSubtype: null</c> + <c>tokensOnly: true</c> (CR 111 — only
///   token creatures), scoped to the source's controller — the same shape as
///   Intangible Virtue, only +2/+2 instead of +1/+1 and
///   no granted keyword. Because <see cref="Majik.Core.Effects.PtEffects.Lord"/> is sealed and
///   exposes no level predicate, the anthem is REGISTERED on the
///   <see cref="ContinuousEffectsService"/> the moment the Class reaches level
///   3 (via the level-up hook), not gated up-front — keeping the well-tested,
///   sim-cloneable lord effect. Classes only gain levels (CR 717 — levels
///   never decrease), so a once-registered level-3 anthem stays correct.
///
/// </summary>
[CardName("Caretaker's Talent")]
public static class CaretakersTalentFactory
{
    public const string CardName = "Caretaker's Talent";
    public const string PrintedManaCost = "{2}{W}";
    public const string Level2Cost = "{W}";
    public const string Level3Cost = "{3}{W}";

    /// <summary>Anthem boost granted to creature tokens you control at level 3.</summary>
    public const int AnthemBonus = 2;

    /// <summary>
    /// Construct Caretaker's Talent with no live runtime services. The
    /// Level-1 token-ETB draw trigger, the two level-up activated abilities,
    /// and the Level-2 becomes-level-2 copy trigger are attached for shape
    /// inspection. This is the overload <see cref="NamedCardFactory"/>
    /// dispatches to.
    /// </summary>
    public static Enchantment Create(Player owner) =>
        Create(owner, triggers: null, eventBus: null, continuousEffects: null, zoneService: null);

    /// <summary>
    /// Construct Caretaker's Talent with optional runtime services.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="triggers">When supplied, the Level-1 token-ETB draw
    /// trigger + the Level-2 becomes-level-2 copy trigger are registered so
    /// the bus surfaces them as pending on matching events.</param>
    /// <param name="eventBus">When supplied, level-up resolutions publish
    /// <see cref="ClassLevelUpEvent"/> (which the copy trigger listens for).</param>
    /// <param name="continuousEffects">When supplied, the Level-3 +2/+2
    /// creature-token anthem is registered against the layers service the
    /// moment the Class reaches level 3.</param>
    /// <param name="zoneService">When supplied, the copied token routes
    /// through <see cref="TokenFactory.CreateOnBattlefield"/> using the
    /// service so the copy publishes <see cref="CardMovedEvent"/> on entry.</param>
    public static Enchantment Create(
        Player owner,
        TriggerManager? triggers,
        IEventBus? eventBus = null,
        ContinuousEffectsService? continuousEffects = null,
        ZoneService? zoneService = null)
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
        // Class state binder (CR 717). MaxLevel=3, per-level costs {W} / {3}{W}.
        // The OnLevelUp hook publishes ClassLevelUpEvent (when a bus exists)
        // AND registers the Level-3 anthem once level 3 is reached.
        // ----------------------------------------------------------------
        var classState = new ClassState(
            maxLevel: 3,
            levelUpCosts: new[]
            {
                ManaCost.Parse(Level2Cost),
                ManaCost.Parse(Level3Cost),
            });

        classState.OnLevelUp = (from, to) =>
        {
            // Publish for the becomes-level-2 copy trigger + UI/bots.
            eventBus?.Publish(new ClassLevelUpEvent(abilitySource, abilitySource.Controller ?? owner, from, to));

            // CR 717.2c — the Level-3 static anthem exists only while at
            // level 3. Register the lord effect the instant the Class reaches
            // level 3 (Classes never lose levels — CR 717, so it stays valid).
            if (to == 3 && continuousEffects != null)
            {
                RegisterLevelThreeAnthem(abilitySource, continuousEffects);
            }
        };

        card.AttachClassState(classState);

        // ----------------------------------------------------------------
        // Level 1 — "Whenever one or more tokens you control enter, draw a
        // card. This ability triggers only once each turn." (CR 603.1 /
        // 603.2c — active from level 1, no level gate.)
        // ----------------------------------------------------------------
        var drawCondition = new BatchedTriggerCondition(Triggers.AfterZoneChange((e, _) =>
        {
            if (e.ToZone != ZoneType.Battlefield) return false;     // entering the battlefield
            if (e.Card is not Permanent perm || !perm.IsToken) return false; // CR 111 — a token
            // CR 603.1 "you control" — the post-ETB controller is the correct read.
            return ReferenceEquals(e.Card.Controller, abilitySource.Controller ?? owner);
        }));

        var drawTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: drawCondition,
            effects: new IEffect[]
            {
                new Effect(
                    $"{CardName}: a token you control entered — draw a card",
                    async rc => await Fx.DrawCardsAsync(rc.You(abilitySource), 1, rc).ConfigureAwait(false)),
            },
            activeZones: new[] { ZoneType.Battlefield })
        {
            OnceEachTurnLine = "Whenever one or more tokens you control enter, draw a card.",
        };

        card.AddAbility(drawTrigger);
        triggers?.RegisterTriggeredAbility(drawTrigger);

        // ----------------------------------------------------------------
        // Level-up activated abilities — CR 717.2a (sequential), sorcery speed
        // (CR 717.2a). Mirrors ArtistsTalentFactory / BanditsTalentFactory.
        // ----------------------------------------------------------------
        card.AddAbility(ClassLevelUp.Ability(card, owner, classState, 2, CardName));
        card.AddAbility(ClassLevelUp.Ability(card, owner, classState, 3, CardName));

        // ----------------------------------------------------------------
        // Level 2 — "When this Class becomes level 2, create a token that's a
        // copy of target token you control." (CR 717.3 / CR 706.)
        // A TriggeredAbility over ClassLevelUpEvent (this Class → level 2)
        // with a 1..1 "target token you control" request. Resolution reuses
        // the common token copy path.
        // ----------------------------------------------------------------
        TriggeredAbility? copyTrigger = null;

        var copyCondition = new EventTriggerCondition<ClassLevelUpEvent>((e, _) =>
            ReferenceEquals(e.Source, abilitySource) && e.ToLevel == 2);

        var copyEffect = new Effect(
            $"{CardName}: create a token that's a copy of target token you control",
            async rc =>
            {
                var controller = rc.You(abilitySource);
                var target = copyTrigger?.ChosenTargets.FirstOrDefault() is { Count: > 0 } chosen
                    ? chosen[0] as Permanent
                    : controller.Zones.Battlefield.CardsView.OfType<Permanent>().FirstOrDefault(card => card.IsToken);
                if (target is { IsToken: true, IsPresentOnBattlefield: true } && target.Controller == controller)
                    await TokenFactory.CreateCopiesAsync(target, controller, rc, zones: ResolvingGame.Zones(rc, zoneService))
                        .ConfigureAwait(false);
            });

        copyTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: copyCondition,
            effects: new IEffect[] { copyEffect },
            activeZones: new[] { ZoneType.Battlefield },
            targetRequests: new[] { TargetRequest.For(TargetSpec.Target("target token you control")) });

        card.AddAbility(copyTrigger);
        triggers?.RegisterTriggeredAbility(copyTrigger);

        return card;
    }

    /// <summary>
    /// CR 613.7c — register the Level-3 "Creature tokens you control get
    /// +2/+2" anthem against <paramref name="continuousEffects"/>. No subtype
    /// gate (<c>matchingSubtype: null</c>), token-only (CR 111), scoped to the
    /// source's controller. Exposed for direct invocation by tests; the live
    /// path registers it via the level-up hook when the Class reaches level 3.
    /// </summary>
    public static void RegisterLevelThreeAnthem(
        Permanent card, ContinuousEffectsService continuousEffects)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(continuousEffects);

        card.ActiveEffects = continuousEffects;
        continuousEffects.Register(PtEffects.Lord(
            source: card,
            matchingSubtype: null,
            power: AnthemBonus,
            toughness: AnthemBonus,
            tokensOnly: true));
    }

}
