using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Apostle's Blessing {1}{W/P}: "Target artifact or creature you control gains protection from artifacts or from the
/// color of your choice until end of turn." The controller chooses the quality as the spell resolves (CR 608.2d),
/// through <see cref="ChosenProtection"/>.
/// </summary>
[CardName("Apostle's Blessing")]
public static class ApostlesBlessingFactory
{
    public const string CardName = "Apostle's Blessing";

    /// <summary>
    /// The printed mana cost, Phyrexian pips kept (CR 107.4f): each is paid with
    /// mana of its colour or 2 life when the spell is cast (ManaPaymentResolver,
    /// #3885).
    /// </summary>
    public const string PrintedManaCost = "{1}{W/P}";

    /// <summary>
    /// Construct an Apostle's Blessing instant owned and controlled by
    /// <paramref name="owner"/>. Card shape only — the resolve-time
    /// <see cref="SpellDefinition"/> is built on demand via
    /// <see cref="BuildSpellDefinition"/>.
    /// </summary>
    public static Instant Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Instant(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);

        // CR 107.4f — Phyrexian marker. Inline attach mirrors
        // Dismember / Surgical Extraction so the dispatcher path
        // doesn't need a KeywordBinder pass.
        card.AddAbility(new KeywordAbility("Phyrexian", card, owner));

        return card;
    }

    /// <summary>
    /// The live cast path's definition (<see cref="Majik.Core.CardData.NamedSpellDefinitions"/>):
    /// the game's own subsystems and players from the cast context.
    /// </summary>
    public static SpellDefinition Definition(Majik.Core.CardData.SpellTemplates.SpellBindContext ctx) =>
        BuildSpellDefinition(ctx.Caster);

    /// <summary>
    /// The resolve definition: one "target artifact or creature you control"; its controller chooses artifacts or a
    /// colour as the spell resolves (CR 608.2d), and the target gains protection from it until end of turn.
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
                    TargetSpec.Matching(
                        "target artifact or creature you control",
                        static view => view.Viewer.Zones.Battlefield.GetCards()
                            .Where(c => CurrentCharacteristics.HasType(c, CardType.Artifact) || CurrentCharacteristics.HasType(c, CardType.Creature))
                            .Cast<object>()
                            .ToList()),
                    BotIntent.Protection),
            },
            EffectFactory: p =>
            {
                var target = p.Targets.Count > 0 && p.Targets[0].Count > 0 ? p.Targets[0][0] as Permanent : null;
                return new IEffect[]
                {
                    new Effect(
                        $"{CardName}: target gains protection (artifacts or chosen colour) EOT",
                        context => target is null
                            ? ValueTask.CompletedTask
                            : ChosenProtection.GrantChosenAsync(
                                context, context.Controller ?? caster, CardName, [target],
                                ChosenProtection.ColorsAndArtifacts)),
                };
            });
    }
}
