using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Spells;

namespace Majik.Core.CardData;

/// <summary>
/// Builds the spell-definition resolver <see cref="Majik.Core.Game.TurnDriver"/>
/// consults at cast time for non-permanent spells (Lightning Bolt, Lava Spike,
/// Boltwave, …). Cards do NOT carry their spell definitions — they are resolved
/// AT CAST TIME, BY NAME, via <see cref="ScryfallCardFactory.LookupSpellDefinition"/>
/// (→ <see cref="OracleSpellBinder.Bind"/>). Without a resolver,
/// <c>TurnDriver.DispatchCast</c> hits the "no SpellDef for instant/sorcery"
/// branch and rotates the card back into hand — every instant/sorcery becomes
/// uncastable.
///
/// <para>
/// Single definition shared by <see cref="Majik.Core.Api.GameFacade"/> (live
/// games) and <see cref="Majik.Core.Simulation.SandboxGame"/> (bot-search
/// sandboxes), so in-sim casting resolves spells through EXACTLY the same
/// binder pipeline as the live engine. Extracted from GameFacade's private
/// <c>BuildSpellDefinitionResolver</c> (same discipline as
/// <c>DeckCardBuilder</c>).
/// </para>
/// </summary>
public static class SpellDefinitionResolverFactory
{
    /// <summary>
    /// The resolver over a game's one <see cref="GameServices"/> bundle, the
    /// same bundle its deck cards are built with (#3654 stage 1).
    /// </summary>
    public static Func<ICard, Player, Majik.Core.Stack.Stack?, SpellDefinition?>? Create(
        ICardRepository? cardRepo, GameServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return Create(cardRepo, services.Replacements, services.Effects, services.Triggers,
            services.EventBus, services.Zones, services.Players);
    }

    /// <summary>
    /// Create a cast-time spell-definition resolver over <paramref name="cardRepo"/>.
    /// Returns null when <paramref name="cardRepo"/> is null — callers preserve
    /// their no-resolver behaviour (TurnDriver's skip-rotate branch).
    ///
    /// <para>
    /// The optional subsystem services are threaded into the underlying
    /// <see cref="ScryfallCardFactory"/> so bound definitions can register
    /// replacement/continuous/triggered effects against the CALLER's game
    /// (facade subsystems for live games, sandbox-local subsystems for sims).
    /// </para>
    /// </summary>
    public static Func<ICard, Player, Majik.Core.Stack.Stack?, SpellDefinition?>? Create(
        ICardRepository? cardRepo,
        ReplacementBus? replacements = null,
        ContinuousEffectsService? effects = null,
        TriggerManager? triggers = null,
        IEventBus? eventBus = null,
        ZoneService? zones = null,
        Func<IReadOnlyList<Player>>? players = null)
    {
        if (cardRepo == null) return null;

        var spellFactory = new ScryfallCardFactory(
            cardRepo,
            replacements: replacements,
            effects: effects,
            triggers: triggers,
            eventBus: eventBus,
            zones: zones,
            players: players);

        return (card, caster, stack) =>
        {
            // A definition card supplies its immutable printed spell and face (CR 113.3a), the announced one while it is cast.
            if (card is Card { Definition: { } printed } defined)
                return FromDefinition(defined, printed.AnnouncedFace(defined) ?? printed.Faces[0]);

            // CR 709.3. The stand-in identifies the face. Its program binds to the physical card.
            if (SplitCards.TryGetHalf(card, out var whole, out var half)
                && whole is Card { Definition: { Layout: Layout.Split } halves } pair)
                return FromSplitHalf(pair, halves, half);

            var name = SplitCards.PrintedName(card);
            // CR 608.3: an explicitly constructed permanent with a vanilla namesake
            // can resolve as itself. It has no printed build to rebind at cast time.
            if (card is Permanent { PrintedBuild: null, PrintedDefinition: null }
                && NamedCardFactory.DefinitionOf(name) is
                {
                    Layout: Layout.Normal,
                    Faces: [{ Abilities.Count: 0, Spell: null, Printed.OracleText: null or "" }],
                })
                return null;

            return spellFactory.LookupSpellDefinitionWithSource(name,
                caster, static raw => raw, stack, card, captureOrigin: true).Definition;
        };
    }

    private static SpellDefinition? FromDefinition(Card card, FaceDef face)
    {
        if (card.Definition is { Layout: Layout.Split } pair)
            return FromSplitHalf(card, pair, ReferenceEquals(face, pair.Faces[0])
                ? SplitCardCast.Half.Left : SplitCardCast.Half.Right);
        return FromFace(card, face) is { } spell
            ? spell with { ProgramOrigin = new(Face: face) }
            : null;
    }

    internal static SpellDefinition? FromSplitHalf(Card card, CardDefinition pair, SplitCardCast.Half half)
    {
        if (!pair.HasSplitSpellFaces) return null;
        var face = pair.Faces[(int)half];
        var form = half == SplitCardCast.Half.Left ? SpellProgramForm.SplitLeft : SpellProgramForm.SplitRight;
        return FromFace(card, face) is { } spell
            ? spell with { ProgramOrigin = new(Face: face, LookupName: pair.Name, Form: form) }
            : null;
    }

    /// <summary>Bind the same printed program to the destination card, caster, stack and services.</summary>
    internal static SpellDefinition? Rebuild(SpellProgramOrigin origin, ICard card, Player caster,
        GameServices services)
    {
        // Rules 702.102d and 707.10. Rebind both immutable operands to the copy's card.
        if (origin is { Form: SpellProgramForm.Fused, Face: { } first, RightFace: { } second })
            return FromFace(card, first) is { } firstHalf && FromFace(card, second) is { } secondHalf
                ? SplitCardCast.BuildFusedDefinition(firstHalf, secondHalf, first.Printed.Name, second.Printed.Name)
                    with { ProgramOrigin = origin }
                : null;
        if (origin.Face is { } face)
            return FromFace(card, face);
        if (origin.Form == SpellProgramForm.Permanent)
            return Game.Casting.CastDefinitions.PlainPermanent;
        if (origin.Form == SpellProgramForm.Adventure)
            return (card as Card)?.AdventureSpec?.BuildDefinition(caster, static raw => raw);
        if (origin.Form == SpellProgramForm.ModalBack)
        {
            var front = (card as Card)?.BackFaceOf ?? card as Card;
            return front?.MdfcState?.CastableBackFace?.BuildDefinition(caster, static raw => raw,
                services.Stack, services.Zones);
        }

        var cards = services.SpellProgramCards;
        if (origin.LookupName is not { } name || cards?.GetByName(name) is not { } row
            || row.ScryfallId != origin.PrintingId)
            return null;

        var factory = new ScryfallCardFactory(cards, replacements: services.Replacements, effects: services.Effects,
            triggers: services.Triggers, eventBus: services.EventBus, zones: services.Zones, players: services.Players);
        if (origin.Route == ScryfallCardFactory.SpellDefinitionSource.SplitHalf)
        {
            // CR 702.102d: reuse the live composition without creating candidate face cards.
            if (SplitCards.For(card) is not { } split) return null;
            SpellDefinition? BindHalf(SplitCardCast.Half half) => factory.BindSplitHalf(row, split[half].Name,
                card, caster, static raw => raw, services.Stack);
            return origin.Form switch
            {
                SpellProgramForm.SplitLeft => BindHalf(SplitCardCast.Half.Left),
                SpellProgramForm.SplitRight => BindHalf(SplitCardCast.Half.Right),
                SpellProgramForm.Fused when BindHalf(SplitCardCast.Half.Left) is { } left
                    && BindHalf(SplitCardCast.Half.Right) is { } right
                    => SplitCardCast.BuildFusedDefinition(left, right, split.Left.Name, split.Right.Name),
                _ => null,
            };
        }

        var (definition, source) = factory.LookupSpellDefinitionWithSource(name, caster, static raw => raw,
            services.Stack, card);
        return source == origin.Route ? definition : null;
    }

    internal static bool HasDefinedSpell(FaceDef face) => face.Spell is not null || EnchantOf(face) is not null
        || OptionalCastPriceDef.Of(face) is not null || HasOnlyCastInstructions(face);

    // CR 702.85a, 608.2c: a sorcery with cascade can be cast even when its own resolution has no instructions.
    private static bool HasOnlyCastInstructions(FaceDef face) =>
        (face.Printed.Types.Contains(CardType.Instant) || face.Printed.Types.Contains(CardType.Sorcery))
        && face.Abilities.Any(ability => ability is AbilityDef.Keyword { Name: Keywords.CascadeHelper.Keyword, Value: null });

    private static SpellDefinition? FromFace(ICard card, FaceDef face)
    {
        var definition = face.Spell is { } spell ? spell.ToSpellDefinition(card, face.Printed)
            : EnchantOf(face) is { } enchant ? EnchantSpell(face, enchant)
            : HasOnlyCastInstructions(face) ? SpellDefinition.Vanilla(static _ => []) with { ProgramOrigin = new(Face: face) }
            : null;
        if (OptionalCastPriceDef.Of(face) is { } price
            && Game.Casting.CastDefinitions.OrPermanent(card, definition) is { } priced)
            definition = priced with { OptionalPrice = price };
        if (CastWayDef.RequiredOf(face) is not { } cast) return definition;

        // CR 118.8, 118.9d: all ways of casting this face include its required payments.
        definition ??= Game.Casting.CastDefinitions.OrPermanent(card, null);
        if (definition is null) return null;
        // CR 107.3a: an X that only the life paid sizes is announced with the cast and is no part of the mana.
        var lifeX = cast.Costs.Any(cost => cost is CostDef.LifeX);
        return definition with
        {
            AdditionalCosts = [.. definition.AdditionalCostsOrEmpty, .. cast.Costs.Select(cost => cost.AsAdditionalCost())],
            HasVariableX = definition.HasVariableX || lifeX,
            XInManaCost = !lifeX || definition.HasVariableX,
        };
    }

    private static SpellDefinition? EnchantSpell(FaceDef face, EnchantCreatureFamily.EnchantCreatureDef enchant)
    {
        var spell = AuraEnchant.Definition(enchant.Words);
        if (spell is null || enchant.Allowed != EnchantCreatureFamily.Host.CreatureCardInAGraveyard) return spell;
        for (var i = 0; i < face.Abilities.Count; i++)
        {
            if (face.Abilities[i] is TriggeredAbilityDef { Effect: EffectDef.ReanimateAndAttach { TargetSlot: null } reanimate })
                return spell with { TargetRequests = [spell.TargetRequests[0] with { Effect = reanimate }] };
        }
        return spell;
    }

    // CR 303.4a, 702.5: the defined enchant ability supplies the Aura's casting target.
    private static EnchantCreatureFamily.EnchantCreatureDef? EnchantOf(FaceDef face) =>
        face.Printed.Subtypes.Contains(CardSubtype.Aura)
            ? face.Abilities.OfType<EnchantCreatureFamily.EnchantCreatureDef>().FirstOrDefault()
            : null;
}
