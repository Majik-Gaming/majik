using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.CardData.MDFCs;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// The front face of Sejiri Shelter // Sejiri Glacier: "Target creature you control gains protection from the color of
/// your choice until end of turn." The controller chooses as the spell resolves (CR 608.2d), through
/// <see cref="ChosenProtection"/>. The front face is not yet offered as a cast (<see cref="UnsupportedSpells"/>).
/// </summary>
[CardName("Sejiri Shelter")]
public static class SejiriShelterFactory
{
    public const string CardName = "Sejiri Shelter";
    public const string BackName = "Sejiri Glacier";

    /// <summary>
    /// Sejiri Shelter as an Instant (identity from JSON) with the <see cref="MdfcState"/> face tracker and the land
    /// back face attached (CR 712).
    /// </summary>
    public static Instant Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var definition = CardDefinitionLoader.FromEmbeddedResource("sejiri-shelter");
        var card = (Instant)CardDefinitionFactory.Build(definition, owner);

        var backFace = MdfcFace.Land(
            BackName,
            (landOwner, _) =>
                SejiriGlacierFactory.Create(landOwner));
        card.MdfcState = new MdfcState(CardName, BackName, backFace);

        return card;
    }

    /// <summary>The resolve definition: one "target creature you control", and the colour chosen as it resolves.</summary>
    public static SpellDefinition BuildSpellDefinition(Player caster, Func<object, object> resolver)
    {
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(resolver);

        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: new[]
            {
                TargetRequest.For(
                    TargetSpec.Matching(
                        "target creature you control",
                        static view => view.Viewer.Zones.Battlefield.GetCards()
                            .Where(c => c.HasType(CardType.Creature))
                            .Cast<object>()
                            .ToList()),
                    BotIntent.Protection),
            },
            EffectFactory: chosen =>
            {
                var raw = chosen.Targets.Count > 0 && chosen.Targets[0].Count > 0 ? chosen.Targets[0][0] : null;
                return new IEffect[]
                {
                    new Effect(
                        $"{CardName}: grant target creature protection from the chosen colour EOT",
                        context => raw is not null && resolver(raw) is Permanent target
                            ? ChosenProtection.GrantChosenAsync(
                                context, context.Controller ?? caster, CardName, [target], ChosenProtection.Colors)
                            : ValueTask.CompletedTask),
                };
            });
    }
}
