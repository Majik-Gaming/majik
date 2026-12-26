using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// The entry or cast origin of the entering creature determines whether this triggers.
/// The delayed return names the original graveyard object (CR 400.7, 603.7c, 603.7e).
/// </summary>
[CardName("Prized Amalgam")]
public static class PrizedAmalgamFactory
{
    public const string CardName = "Prized Amalgam";
    public const string PrintedManaCost = "{1}{U}{B}";

    /// <summary>
    /// Construct Prized Amalgam with no runtime service wiring. Shape /
    /// dispatch path — the graveyard-resident trigger is attached
    /// structurally but not registered with a <see cref="TriggerManager"/>.
    /// </summary>
    public static Creature Create(Player owner) =>
        Create(owner, zoneService: null, triggers: null);

    /// <summary>
    /// The real game's build (#3929): the game's zone service and trigger
    /// manager, so the delayed end-step return is registered. Before this the
    /// deck build called <see cref="Create(Player)"/>, whose trigger had no
    /// manager to register the return with, so it never came back.
    /// </summary>
    public static Creature Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        // The graveyard-resident trigger is bound by the trigger manager as
        // the card moves (CR 603.6d); nothing is registered at build.
        return Create(ctx.Owner, ctx.Services.Zones, ctx.Services.Triggers, registerAtBuild: false);
    }

    /// <summary>
    /// Construct Prized Amalgam with full runtime wiring.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="zoneService">Zone-service used by the delayed end-step
    /// trigger to move Amalgam from graveyard to battlefield so ETB triggers
    /// fire (CR 603.6a). May be null — raw zone move performed instead.</param>
    /// <param name="triggers">Trigger manager for graveyard-resident
    /// + delayed trigger registration (CR 603.6d / CR 603.7). May be null —
    /// trigger is attached structurally but not registered.</param>
    internal static Creature Create(
        Player owner,
        ZoneService? zoneService,
        TriggerManager? triggers,
        bool registerAtBuild = true)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: 3,
            toughness: 3,
            subtypes: new[] { CardSubtype.Zombie });
        Permanent abilitySource = card;

        card.SetOwner(owner);
        card.SetController(owner);

        // #3929 — the printed text: "Whenever a creature enters, if it
        // entered from your graveyard or you cast it from your graveyard".
        // Any creature, either player's control; the origin is the shared
        // class check. (The old shape fired on any creature you control.)
        var anotherCreatureEtbCondition = Triggers.AfterZoneChange((e, _) =>
            CurrentCharacteristics.HasType(e.Card, CardType.Creature)
            && !ReferenceEquals(e.Card, abilitySource)
            && Triggers.EnteredFromYourGraveyardOrCastFromIt(e, owner));

        var registerDelayedEffect = Effect.WithContext(
            $"{CardName}: register delayed end-step return (tapped)",
            rc =>
            {
                var triggersInPlay = ResolvingGame.Triggers(rc, triggers);
                if (triggersInPlay == null) return;
                // CR 603.7 — capture the registration moment so the
                // delayed trigger fires on the NEXT End step, not one
                // that has already fired in the same priority window.
                var registeredAt = Majik.Core.Game.LogicalClockScope.Current.NextTimestamp();

                var returnTappedEffect = Effect.WithContext(
                    $"{CardName}: return from graveyard to battlefield tapped (delayed)",
                    ctx =>
                    {
                        var zoneServiceInPlay = ResolvingGame.Zones(ctx, zoneService);
                        if (!ctx.SourceIsStillThatCard(abilitySource, ZoneType.Graveyard)) return;
                        if (!owner.Zones.Graveyard.GetCards().Contains(abilitySource)) return;

                        // "tapped": the status it enters with (CR 110.5b).
                        Majik.Core.Services.ZoneService.PutOntoBattlefieldTapped(abilitySource, owner, zoneServiceInPlay);
                    });

                // CR 603.7c, 603.7e. The delay inherits the first firing's source even if
                // the physical card already left and returned before this resolution.
                var about = About.Objects(new TriggeringObject(abilitySource, rc.SourceObject ?? abilitySource.Ref));
                var operands = DelayedObjectOperands.Capture(rc, abilitySource, about);
                var delayed = new DelayedTriggeredAbility(
                    restored: null,
                    source: abilitySource,
                    controller: owner,
                    about: about,
                    creationSource: operands.CreationSource,
                    condition: new EventTriggerCondition<StepStartedEvent>(
                        (e, _) => e.StepType == StepStateType.End
                                  && e.Timestamp > registeredAt),
                    effects: new IEffect[] { returnTappedEffect });

                triggersInPlay.RegisterDelayed(delayed);
            });

        var etbTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: anotherCreatureEtbCondition,
            effects: new IEffect[] { registerDelayedEffect },
            // The printed condition concerns the entry event, already checked above.
            activeZones: new[] { ZoneType.Graveyard });

        card.AddAbility(etbTrigger);
        if (registerAtBuild) triggers?.RegisterTriggeredAbility(etbTrigger);

        return card;
    }
}
