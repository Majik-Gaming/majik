using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Acrobatic Maneuver (Kaladesh, {2}{W}).
///
/// Instant. Scryfall oracle (verified):
///   "Exile target creature you control, then return that card to the
///    battlefield under its owner's control.
///    Draw a card."
///
/// Acrobatic Maneuver is the canonical "Cloudshift plus a cantrip" — the
/// flicker half is identical to <see cref="CloudshiftFactory"/>'s body
/// (CR 701.21 + CR 614, returned creature is a new object per CR 400.7),
/// followed by a card draw under the spell's controller (CR 121.1).
///
/// ## Implemented (v1)
/// - Instant shape, mana cost {2}{W}, owner / controller.
/// - <b>Cast body</b> — <see cref="BuildSpellDefinition"/> returns a
///   <see cref="SpellDefinition"/> with a single 1..1 "target creature you
///   control" <see cref="TargetRequest"/>. Live target filter
///   walks the casting controller's battlefield for Creature permanents
///   (controller-scoped — CR 109.5 "you control" reads
///   <see cref="Permanent.Controller"/>). Bot intent
///   <see cref="BotIntent.Protection"/>.
/// - <b>Resolve</b>: the resolver checks the sole target (CR 608.2b).
///   Exile the creature (CR 701.21), return it under its owner's control,
///   then draw for the resolving controller (CR 121.1, 608.2c).
///
/// ## Deferred (v1 gaps)
/// - <b>Token blink</b>: tokens exiled cease to exist (CR 111.8). The
///   return guards on <c>Zone == Exile</c> so a vanished token is
///   skipped (same defensive posture as <see cref="CloudshiftFactory"/>
///   / <see cref="EphemerateFactory"/>).
/// - <b>Synchronous ETB-trigger ordering</b>: both the exile and the
///   re-enter publish <see cref="Majik.Core.Events.CardMovedEvent"/>
///   indirectly through the owner's zone collections; downstream ETB
///   triggers stack in registration order. Same posture as Cloudshift /
///   Ephemerate at v1.
/// </summary>
[CardName("Acrobatic Maneuver")]
public static class AcrobaticManeuverFactory
{
    public const string CardName = "Acrobatic Maneuver";
    public const string PrintedManaCost = "{2}{W}";

    /// <summary>Construct Acrobatic Maneuver as an Instant owned and
    /// controlled by <paramref name="owner"/>. Card shape only — the
    /// resolve closure is produced by <see cref="BuildSpellDefinition"/>.
    /// </summary>
    public static Instant Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Instant(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);
        return card;
    }

    /// <summary>#3741 — the cast-time definition a real game uses
    /// (<see cref="NamedSpellDefinitions"/>). Without it no template may bind
    /// this text, and the generic exile template used to, so the creature
    /// was exiled for good.</summary>
    public static SpellDefinition Definition(Majik.Core.CardData.SpellTemplates.SpellBindContext ctx) =>
        BuildSpellDefinition(ctx.Caster);

    /// <summary>
    /// Build the <see cref="SpellDefinition"/> for Acrobatic Maneuver.
    /// Single 1..1 "target creature you control" request; on resolve,
    /// exile-then-immediate-return via owner-routed zone moves, then the
    /// spell's controller draws one card (CR 121.1). The resolver skips both
    /// instructions when the target is illegal (CR 608.2b).
    /// </summary>
    public static SpellDefinition BuildSpellDefinition(Player caster)
    {
        ArgumentNullException.ThrowIfNull(caster);

        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: new[]
            {
                TargetRequest.For(
                    TargetSpec.Target("target creature you control"),
                    BotIntent.Protection,
                    bringsItsPool: true),
            },
            EffectFactory: chosen =>
            {
                // Even an empty-target cast still resolves the draw rider —
                // but with no chosen target the spell would have failed to
                // be cast (MinTargets = 1). Bail cleanly if the target
                // shape isn't honoured by the caller.
                if (chosen.Targets.Count == 0 || chosen.Targets[0].Count == 0)
                {
                    return Array.Empty<IEffect>();
                }
                if (chosen.Targets[0][0] is not Permanent target || !target.IsEffectivelyCreature())
                {
                    return Array.Empty<IEffect>();
                }

                return new IEffect[]
                {
                    new Effect(
                        $"{CardName}: exile target creature you control, return it, then draw a card",
                        async rc =>
                        {
                            // The resolver has already checked the spell's sole target (CR 608.2b).
                            var flickerLegal =
                                target.Zone == ZoneType.Battlefield
                                && ReferenceEquals(target.Controller, caster);

                            if (flickerLegal)
                            {
                                var targetOwner = target.Owner ?? caster;

                                // CR 701.21 — Exile.
                                await Fx.MoveToExileAsync(target, rc).ConfigureAwait(false);

                                // CR 614 — return under the owner's control,
                                // same resolution. Re-entered card is a new
                                // object per CR 400.7.
                                if (target.Zone == ZoneType.Exile)
                                {
                                    targetOwner.Zones.Exile.RemoveCard(target);
                                    targetOwner.Zones.Battlefield.AddCard(target);
                                    target.SetZone(ZoneType.Battlefield);
                                    target.SetController(targetOwner);
                                }
                            }

                            // CR 608.2c, 121.6 — finish the flicker before the draw.
                            await Fx.DrawCardsAsync(rc.YouOf(caster), 1, rc).ConfigureAwait(false);
                        }),
                };
            });
    }
}
