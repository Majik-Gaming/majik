using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.Core.Targeting;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.CardData.Factories;

/// <summary>Legion Warboss uses the shared mentor trigger (CR 702.134a), and creates a Goblin
/// at the beginning of combat with haste and an attack requirement (CR 702.10, 508.1d).</summary>
[CardName("Legion Warboss")]
public static class LegionWarbossFactory
{
    public const string CardName = "Legion Warboss";
    public const string Slug = "legion-warboss";
    public const int TokenPower = 1;
    public const int TokenToughness = 1;

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);

        card.AddAbility(new KeywordAbility(KeywordTriggers.Mentor, card, owner));
        card.AddAbility(KeywordTriggers.Build(KeywordTriggers.Mentor, card, owner));

        Permanent source = card;
        var beginCombat = Effect.WithContext(
            $"{CardName}: at beginning of combat, create a 1/1 red Goblin token with haste (attacks if able)",
            rc => CreateGoblinToken(rc.You(source), ResolvingGame.Zones(rc, built: null)));
        card.AddAbility(new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnStepBegin(owner, StepStateType.BeginningOfCombat),
            effects: [beginCombat],
            activeZones: [ZoneType.Battlefield]));
        return card;
    }

    /// <summary>
    /// CR 111 / CR 111.4 — create one 1/1 red Goblin creature token under
    /// <paramref name="controller"/>'s control, grant it Haste until end of
    /// turn (CR 702.10 / 613.1c) and clear summoning sickness so it can be
    /// declared as an attacker the same turn. The "attacks this combat if
    /// able" must-attack requirement (CR 508.1a) is recorded as an
    /// "AttacksThisCombat" <see cref="KeywordAbility"/> marker, now ENFORCED at
    /// declare-attackers by <see cref="Majik.Core.Combat.CombatFlow"/> (same
    /// path as <see cref="UlamogsCrusherFactory"/>).
    /// </summary>
    public static Creature CreateGoblinToken(
        Player controller,
        ZoneService? zoneService = null)
    {
        System.ArgumentNullException.ThrowIfNull(controller);

        var spec = new TokenFactory.TokenSpec(
            Power: TokenPower,
            Toughness: TokenToughness,
            Subtypes: new[] { CardSubtype.Goblin },
            Keywords: null,
            // CR 105 / CR 111.4 — printed "1/1 red Goblin creature token".
            Colors: new[] { Majik.Core.ValueObjects.ManaColor.Red });

        var token = TokenFactory.CreateOnBattlefield(spec, controller, zoneService);

        // "That token gains haste until end of turn." CR 613.1c (Layer 6)
        // keyword grant + CR 702.10b summoning-sickness lift so it can be
        // declared as an attacker the same turn. A freshly-minted token has
        // no ContinuousEffectsService wired, so attach one and register the
        // EOT grant against it (the grant expires via the service's cleanup
        // pass, CR 514.2). HasHaste reads the computed keyword set off this
        // service.
        //
        // Busless CES is safe here: this token is a fixed 1/1 red Goblin
        // (TokenPower/TokenToughness), NOT a characteristic-defining-ability
        // permanent — its P/T never depends on external game state, and the
        // only effect ever registered on this service is the keyword-only Haste
        // grant above. With no CDA read, the generation cache never needs to
        // invalidate on an external event, so no bus wiring is required (the
        // bus is also not threaded this deep — CreateGoblinToken only has the
        // ZoneService). If this token ever gains a CDA, bus-wire this instance.
        token.ActiveEffects ??= new ContinuousEffectsService();
        token.ActiveEffects.Register(
            AbilityEffects.GrantUntilEndOfTurn(token, "Haste"));
        token.HasSummoningSickness = false;

        // "and attacks this combat if able." CR 508.1a must-attack
        // requirement — the marker is now ENFORCED by CombatFlow
        // (CombatAbilities.MustAttackEachCombat recognises "AttacksThisCombat"),
        // so the token is force-declared into combat when able. Same posture as
        // Ulamog's Crusher's permanent "attacks each combat if able" static.
        token.AddAbility(new KeywordAbility("AttacksThisCombat", token, controller));

        return token;
    }
}
