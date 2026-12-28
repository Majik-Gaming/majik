using Majik.Core.Definitions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 503.1, 603.1, 119.10, 614.1a: damage to the player whose upkeep begins,
/// and a standing replacement that sets any gain to zero.</summary>
[CardName("Sulfuric Vortex")]
public static class SulfuricVortexFactory
{
    public const string CardName = "Sulfuric Vortex";
    public const string PrintedManaCost = "{1}{R}{R}";
    public const int UpkeepDamage = 2;

    /// <summary>
    /// Construct Sulfuric Vortex with no live runtime services. Both
    /// abilities are attached for shape observability; nothing is
    /// registered on a trigger manager or replacement bus.
    /// </summary>
    public static Enchantment Create(Player owner) =>
        Create(owner, triggers: null, replacements: null);

    /// <summary>Wire the standing replacement to the game that creates the card.</summary>
    public static Enchantment Create(CardBuildContext context) =>
        Create(context.Owner, triggers: null, replacements: context.Services.Replacements);

    /// <summary>
    /// Construct Sulfuric Vortex with optional runtime services.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="triggers">Trigger manager — when supplied, the
    /// each-player's-upkeep ping registers so the bus drives it
    /// automatically.</param>
    /// <param name="replacements">Replacement bus — when supplied, the
    /// "a player gains no life instead" static registers as a
    /// <see cref="LifeGainIntent"/> replacement (CR 614.1a, 119.10) that
    /// rewrites every gain to zero. Without a bus the static silently
    /// no-ops.</param>
    internal static Enchantment Create(
        Player owner,
        TriggerManager? triggers,
        ReplacementBus? replacements)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Enchantment(CardName, PrintedManaCost);
        Permanent abilitySource = card;
        card.SetOwner(owner);
        card.SetController(owner);

        // ----------------------------------------------------------------
        // Upkeep ping — CR 603.1 / CR 500.4.
        //   "At the beginning of each player's upkeep, Sulfuric Vortex
        //    deals 2 damage to that player."
        // Unlike Roiling Vortex this is symmetric AND fires on every
        // player's upkeep (active player whose upkeep is starting). We
        // capture the active player on the StepStartedEvent and the
        // resolved ability deals damage to that player.
        // ----------------------------------------------------------------
        Player? upkeepPlayer = null;

        var upkeepCondition = new EventTriggerCondition<StepStartedEvent>((e, _) =>
        {
            if (e.StepType != StepStateType.Upkeep) return false;
            upkeepPlayer = e.Player;
            return true;
        });

        var upkeepEffect = new Effect(
            $"{CardName}: deal {UpkeepDamage} damage to the active player at upkeep",
            () =>
            {
                // CR 113.7a, 603.6a — the ability resolves even if its source has left the battlefield.
                var target = upkeepPlayer;
                upkeepPlayer = null;
                if (target == null) return;
                if (target.HasLost) return;
                Majik.Core.Primitives.Fx.DealDamageFrom(abilitySource, target, UpkeepDamage); // #3991
            });

        var upkeepTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: upkeepCondition,
            effects: new IEffect[] { upkeepEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(upkeepTrigger);
        triggers?.RegisterTriggeredAbility(upkeepTrigger);

        var standing = new FrameBuildContext.StaticAbility();
        card.AddAbility(standing);
        replacements?.Register(new LifeGainReplacement(card, new(TriggerPlayer.APlayer, LifeGainChange.GainNone), standing));

        return card;
    }
}
