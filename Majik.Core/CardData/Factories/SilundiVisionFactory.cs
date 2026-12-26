using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.CardData.MDFCs;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for the FRONT face of the modal double-faced card
/// Silundi Vision // Silundi Isle (Zendikar Rising, {2}{U}).
///
/// Instant. Oracle text (front, verified against Scryfall):
///   "Look at the top six cards of your library. You may reveal an instant
///    or sorcery card from among them and put it into your hand. Put the
///    rest on the bottom of your library in a random order."
///
/// Back face — <see cref="SilundiIsleFactory"/> (Land — "This land enters
/// tapped." / "{T}: Add {U}.").
///
/// The spell is one call of <see cref="RevealAndChoose.LookRevealAndTakeAsync"/>.
/// </summary>
[CardName("Silundi Vision")]
public static class SilundiVisionFactory
{
    public const string CardName = "Silundi Vision";
    public const string BackName = "Silundi Isle";
    public const int PeekCount = 6;

    /// <summary>
    /// Construct Silundi Vision as an Instant (identity from JSON) with the
    /// <see cref="MdfcState"/> face tracker attached. The resolve-time dig
    /// effect is built on demand via <see cref="BuildResolveEffect"/>.
    /// </summary>
    public static Instant Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Identity + printed cost come from JSON.
        var definition = CardDefinitionLoader.FromEmbeddedResource("silundi-vision");
        var card = (Instant)CardDefinitionFactory.Build(definition, owner);

        // CR 711 / 712 — attach the MDFC face tracker so the printed
        // back-face name is observable from the front-face card object.
        // CR 712.3 / 712.6e — attach the MDFC face tracker WITH a castable
        // back-face descriptor (deferral #3, real cast-either-face). The
        // back face is the LAND back face played with no stack; MdfcCastFlow
        // offers the controller a face choice at cast time and materializes
        // a fresh back-face land instance when chosen. No transform happens.
        var backFace = MdfcFace.Land(
            BackName,
            static (landOwner, replacements) =>
                SilundiIsleFactory.Create(landOwner, replacements));
        card.MdfcState = new MdfcState(CardName, BackName, backFace);

        return card;
    }

    /// <summary>The spell as it is cast (<see cref="NamedSpellDefinitions"/>).</summary>
    public static SpellDefinition Definition(SpellBindContext ctx) => new(
        Modes: [], HasVariableX: false, TargetRequests: [], EffectFactory: _ => BuildResolveEffect(ctx.Caster));

    /// <summary>CR 608.2d, 701.20a: may reveal an instant or sorcery card into hand; the rest on the bottom in a
    /// random order (CR 401.4).</summary>
    public static IReadOnlyList<IEffect> BuildResolveEffect(Player caster)
    {
        ArgumentNullException.ThrowIfNull(caster);
        return
        [
            new Effect(CardName, async ctx => await RevealAndChoose.LookRevealAndTakeAsync(ctx, ctx.YouOf(caster), PeekCount,
                static c => CurrentCharacteristics.HasType(c, CardType.Instant) || CurrentCharacteristics.HasType(c, CardType.Sorcery),
                "instant or sorcery card", CardName).ConfigureAwait(false)),
        ];
    }
}
