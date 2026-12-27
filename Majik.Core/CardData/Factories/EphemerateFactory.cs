using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Ephemerate (Modern Horizons, {W}).
///
/// Instant. Oracle text:
///   "Exile target creature you control, then return that card to the
///    battlefield under its owner's control.
///    Rebound (If you cast this spell from your hand, exile it as it
///    resolves. At the beginning of your next upkeep, you may cast this
///    card from exile without paying its mana cost.)"
///
/// CR 701.21 + CR 614 — Ephemerate is Cloudshift with Rebound (CR 702.88).
/// The flicker half is identical to <see cref="CloudshiftFactory"/>; the
/// Rebound rider gives Modern decks the doubled-ETB engine that makes
/// Ephemerate a Stoneforge Mystic / Skyclave Apparition staple.
///
/// ## Implemented (v1)
/// - Instant shape, mana cost {W}.
/// - <b>Cast body</b>: single 1..1 "target creature you control"
///   <see cref="TargetRequest"/> via <see cref="BuildSpellDefinition"/>.
///   Same controller-scoped gather as Cloudshift (CR 109.5).
/// - <b>Resolve</b>: re-checks the target is still a controller-side
///   battlefield Creature (CR 608.2b — illegal target → no effect). Moves
///   the creature Battlefield → Exile (CR 701.21), then immediately moves
///   it Exile → Battlefield under its owner's control (CR 614). Token
///   blink defensively guards on <c>Zone == Exile</c> before the return.
/// - Rebound uses the shared stack-exit replacement and upkeep cast (CR 702.88).
/// </summary>
[CardName("Ephemerate")]
public static class EphemerateFactory
{
    public const string CardName = "Ephemerate";
    public const string PrintedManaCost = "{W}";

    /// <summary>Construct Ephemerate as an Instant owned and controlled by
    /// <paramref name="owner"/>. Attaches the marker consumed by the shared
    /// rebound mechanism (CR 702.88).</summary>
    public static Instant Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Instant(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);

        card.AddAbility(new KeywordAbility(Keywords.Rebound.Keyword, card, owner));

        return card;
    }

    /// <summary>#3741 — the cast-time definition a real game uses
    /// (<see cref="NamedSpellDefinitions"/>). Without it no template may bind
    /// this text, and the generic exile template used to, so the creature
    /// was exiled for good.</summary>
    public static SpellDefinition Definition(Majik.Core.CardData.SpellTemplates.SpellBindContext ctx) =>
        BuildSpellDefinition(ctx.Caster);

    /// <summary>
    /// Build the <see cref="SpellDefinition"/> for Ephemerate. Same shape
    /// as <see cref="CloudshiftFactory.BuildSpellDefinition"/> — single
    /// 1..1 "target creature you control" + immediate exile/return body.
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
                        $"{CardName}: exile target creature you control, then return it",
                        async rc =>
                        {
                            // CR 608.2b — resolution-time legality re-check.
                            if (target.Zone != ZoneType.Battlefield) return;
                            if (!ReferenceEquals(target.Controller, caster)) return;

                            var targetOwner = target.Owner ?? caster;

                            // CR 701.21 — Exile via owner-routed zone moves.
                            await Majik.Core.Primitives.Fx.MoveToExileAsync(target, rc).ConfigureAwait(false);

                            // CR 614 — return to battlefield under owner's
                            // control, same resolution (no delayed trigger).
                            // CR 400.7 — the returned card is a new object.
                            if (target.Zone != ZoneType.Exile) return; // token cleanup defensively

                            targetOwner.Zones.Exile.RemoveCard(target);
                            targetOwner.Zones.Battlefield.AddCard(target);
                            target.SetZone(ZoneType.Battlefield);
                            target.SetController(targetOwner);
                        }),
                };
            });
    }
}
