using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Sejiri Steppe (Zendikar, colourless cost — a {W}
/// utility land).
///
/// Land. Oracle text (verified against Scryfall):
///   "This land enters tapped.
///    When this land enters, target creature you control gains protection from
///    the color of your choice until end of turn.
///    {T}: Add {W}."
///
/// ## Implementation
///
/// The land shell — name, Land type, and the single <b>{T}: Add {W}</b> mana
/// ability (CR 605.1 — mana abilities don't use the stack) — is declared
/// declaratively in <c>Majik.Core/CardData/Cards/sejiri-steppe.json</c> and
/// materialized via <see cref="CardDefinitionFactory"/>, mirroring the
/// JSON-driven posture of <see cref="SejiriGlacierFactory"/> (the structurally
/// identical "{T}: Add {W}" tapped land).
///
/// The <b>ETB triggered ability</b> (CR 603.1) is attached in code. It targets a creature you control; the colour is
/// chosen as it resolves (CR 608.2d), through <see cref="ChosenProtection"/>.
///
/// ## Enters tapped (CR 614.1c)
///
/// "This land enters tapped." is an unconditional enters-tapped replacement.
/// On the production load path it is matched off the printed oracle text by
/// <see cref="Majik.Core.CardData.EntersTappedBinder"/>; this factory builds
/// the land WITHOUT that replacement — same test-convenience posture as the
/// Refuge cycle and <see cref="SejiriGlacierFactory"/>.
///
/// </summary>
[CardName("Sejiri Steppe")]
public static class SejiriSteppeFactory
{
    public const string CardName = "Sejiri Steppe";
    public const string Slug = "sejiri-steppe";

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource(Slug);

    /// <summary>
    /// Sejiri Steppe owned and controlled by <paramref name="owner"/>. Identity and "{T}: Add {W}" come from JSON; the
    /// enters trigger is attached here. Its controller chooses the colour as it resolves (CR 608.2d).
    /// </summary>
    public static Land Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var land = (Land)CardDefinitionFactory.Build(Definition, owner);

        // ---------------------------------------------------------------
        // ETB triggered ability (CR 603.1):
        //   "When this land enters, target creature you control gains
        //    protection from the color of your choice until end of turn."
        // Single 1..1 "target creature you control" request, gathered live
        // from the controller's battlefield creatures (CR 109.5 — controller
        // resolved at gather time so a control change carries the trigger).
        // ---------------------------------------------------------------
        var grantEffect = new Effect(
            $"{CardName}: target creature you control gains protection from the chosen colour EOT",
            context => context.ChosenTargets is [[Permanent target, ..], ..]
                ? ChosenProtection.GrantChosenAsync(
                    context, context.Controller, CardName, [target], ChosenProtection.Colors)
                : ValueTask.CompletedTask);

        var trigger = new TriggeredAbility(
            source: land,
            controller: owner,
            condition: Triggers.OnEnterBattlefieldSelf(land),
            effects: new IEffect[] { grantEffect },
            activeZones: new[] { ZoneType.Battlefield },
            targetRequests: new[]
            {
                TargetRequest.For(
                    TargetSpec.Matching(
                        "target creature you control",
                        static view => (view.Viewer).Zones.Battlefield.GetCards()
                            .Where(c => CurrentCharacteristics.HasType(c, CardType.Creature))
                            .Cast<object>()
                            .ToList()),
                    BotIntent.Protection),
            });

        land.AddAbility(trigger);

        return land;
    }
}
