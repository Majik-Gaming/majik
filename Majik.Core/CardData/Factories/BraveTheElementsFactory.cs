using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Brave the Elements {W}: "Choose a color. White creatures you control gain protection from the chosen color until end
/// of turn." The colour is chosen as the spell resolves (CR 608.2d), through <see cref="ChosenProtection"/>, and the
/// creatures are those that are white and controlled then (CR 608.2c, 611.2c).
/// </summary>
[CardName("Brave the Elements")]
public static class BraveTheElementsFactory
{
    public const string CardName = "Brave the Elements";
    public const string Slug = "brave-the-elements";
    public const string PrintedManaCost = "{W}";

    /// <summary>Construct Brave the Elements from the embedded JSON definition.</summary>
    public static Instant Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var def = CardDefinitionLoader.FromEmbeddedResource(Slug);
        return (Instant)CardDefinitionFactory.Build(def, owner);
    }

    /// <summary>
    /// The live cast path's definition (<see cref="Majik.Core.CardData.NamedSpellDefinitions"/>):
    /// the game's own subsystems and players from the cast context.
    /// </summary>
    public static SpellDefinition Definition(Majik.Core.CardData.SpellTemplates.SpellBindContext ctx) =>
        BuildDefinition(ctx.Caster);

    /// <summary>The resolve definition: no targets; its controller chooses a colour as it resolves.</summary>
    public static SpellDefinition BuildDefinition(Player caster)
    {
        ArgumentNullException.ThrowIfNull(caster);

        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: Array.Empty<TargetRequest>(),
            EffectFactory: _ =>
            [
                new Effect(
                    $"{CardName}: white creatures you control gain protection from the chosen color until end of turn",
                    context =>
                    {
                        var controller = context.Controller ?? caster;
                        var white = controller.Zones.Battlefield.GetCards().OfType<Permanent>()
                            .Where(c => CurrentCharacteristics.HasType(c, Cards.Types.CardType.Creature)
                                && CardColors.GetColors(c).Contains(ManaColor.White));
                        return ChosenProtection.GrantChosenAsync(
                            context, controller, CardName, white, ChosenProtection.Colors);
                    }),
            ]);
    }
}
