using Majik.Core.Targeting;
using Majik.Core.Cards.Types;
using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Chromatic Lantern (Guilds of Ravnica, {3} Artifact).
///
/// Oracle text (verified against Scryfall):
///   "Lands you control have "{T}: Add one mana of any color."
///    {T}: Add one mana of any color."
///
/// ## Implementation
///
/// - Artifact body / identity + the lantern's OWN "{T}: Add one mana of any
///   color" — five <see cref="ManaAbility"/> instances (one per WUBRG),
///   carried in <c>Majik.Core/CardData/Cards/chromatic-lantern.json</c> as
///   five <c>{ "kind": "mana" }</c> entries. Same any-colour modelling as
///   Manalith (CR 605.1a — "any color" = five distinct single-colour mana
///   abilities).
///
/// - "Lands you control have '{T}: Add one mana of any color.'" — a
///   CR 613.1f Layer-6 group ability-grant via
///   <see cref="Majik.Core.Effects.AbilityEffects.PermanentsHave"/>, held while
///   the lantern is on the battlefield. Scope = every Land the
///   lantern's controller controls; each member is granted five fresh
///   single-colour <see cref="ManaAbility"/> instances. Membership is not locked
///   (CR 611.3a), and it is by effective controller across every battlefield
///   (CR 109.5); the granted abilities surface through
///   <see cref="EffectiveManaAbilities"/> so each land taps for any colour.
/// </summary>
[CardName("Chromatic Lantern")]
public static class ChromaticLanternFactory
{
    public const string CardName = "Chromatic Lantern";

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("chromatic-lantern");

    /// <summary>Chromatic Lantern as a game builds it. CR 613.1f, 611.3a — "Lands
    /// you control have …" is held while the lantern is on the battlefield.</summary>
    public static Artifact Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var lantern = Create(ctx.Owner);
        ctx.ContinuousEffectWhileOnBattlefield(lantern, static source => AbilityEffects.PermanentsHave(
            source,
            ObjectFilter.Is(CardType.Land) & ObjectFilter.YouControl,
            GrantedAbility.ActivatedSet("{T}: Add one mana of any color.", member => BuildAnyColorMana(member, source))));
        return lantern;
    }

    /// <summary>The card and its own mana abilities, with no game to hold the
    /// grant.</summary>
    public static Artifact Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return (Artifact)CardDefinitionFactory.Build(Definition, owner);
    }

    /// <summary>
    /// CR 605.1a — "Add one mana of any color" modelled as five single-colour
    /// <see cref="ManaAbility"/> instances. Each is sourced on the granting
    /// land <paramref name="member"/> and controlled by the lantern's current
    /// controller, with the implicit {T} self-tap baked into the cost.
    /// </summary>
    private static IReadOnlyList<IAbility> BuildAnyColorMana(Permanent member, Permanent lantern)
    {
        var controller = member.Controller ?? lantern.Controller
            ?? throw new InvalidOperationException(
                "Cannot grant any-colour mana ability: no controller set.");
        return new IAbility[]
        {
            new ManaAbility(member, controller, ManaCost.Parse("W")),
            new ManaAbility(member, controller, ManaCost.Parse("U")),
            new ManaAbility(member, controller, ManaCost.Parse("B")),
            new ManaAbility(member, controller, ManaCost.Parse("R")),
            new ManaAbility(member, controller, ManaCost.Parse("G")),
        };
    }
}
