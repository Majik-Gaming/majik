using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #3654 stage 1 — the double-registration guard. A factory that declares
/// <c>Create(CardBuildContext)</c> is authoritative for its card: building it
/// through the deck path (factory plus the additive binder overlay) must
/// register exactly what the factory alone registers on every service, and
    /// must preserve the printed and factory keyword counts. A binder that registers
/// a second enters-tapped replacement, trigger, continuous effect or event
/// handler on top of the factory's own fails here.
/// </summary>
[Trait("Category", "Guard")]
public sealed class CardBuildContextGuardTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    public static TheoryData<string> ContextNames()
    {
        var data = new TheoryData<string>();
        foreach (var n in NamedCardFactory.ContextEntryPointNames) data.Add(n);
        return data;
    }

    [Fact]
    public void SomeFactoriesDeclareTheContextEntryPoint()
        => NamedCardFactory.ContextEntryPointNames.Should().NotBeEmpty();

    [Fact]
    public void TypedStaticCombatRuleRegistersOnceAndLeavesWithItsSource()
    {
        using var game = new TestGame();
        var effects = game.Services.Effects;
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var ctx = new CardBuildContext(game.Alice, null, game.Services);
        var before = effects.EffectCount;
        ctx.ContinuousEffectWhileOnBattlefield(source, CombatRestriction.CannotBlock, Selector.Source);
        effects.EffectCount.Should().Be(before);
        for (var entry = 0; entry < 2; entry++)
        {
            game.Services.Zones.MoveCard(source, source.Zone, ZoneType.Battlefield, game.Alice);
            source.ActiveBattlefieldRegistrations.Should().Be(1);
            effects.EffectCount.Should().Be(before + 1);
            effects.HasRestriction(source, CombatRestriction.CannotBlock).Should().BeTrue();
            game.Leave(source, ZoneType.Exile);
            source.ActiveBattlefieldRegistrations.Should().Be(0);
            effects.EffectCount.Should().Be(before);
            effects.HasRestriction(source, CombatRestriction.CannotBlock).Should().BeFalse();
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(ContextNames))]
    public void DeckBuild_RegistersExactlyWhatTheFactoryRegisters(string name)
    {
        var entity = Repo.GetByName(name);
        entity.Should().NotBeNull($"{name} must be in the card data");

        var (direct, directServices) = Built(name, deckPath: false);
        var (deck, deckServices) = Built(name, deckPath: true);

        // A permanent deck build binds both faces. Include the independently built
        // land back's entry effects in the factory comparison (CR 712.6e).
        if (direct is Permanent { MdfcState.CastableBackFace: { IsLand: true } back })
            back.BuildCard(direct.Owner!, directServices.Replacements);

        Counts(deckServices).Should().BeEquivalentTo(Counts(directServices),
            $"building {name} through the deck path must register exactly what its factory registers");

        // CR 702.108b — a card may print a keyword twice (Thor Odinson), and then has that many.
        var printed = PrintedKeywords(entity!);
        WrongKeywordCounts(Keywords(deck), Keywords(direct), printed).Should().BeEmpty(
            $"{name} must keep its factory's keywords and get no extra copies");

        var directMana = Abilities(direct).OfType<IManaAbility>().Count();
        var deckMana = Abilities(deck).OfType<IManaAbility>().Count();
        if (directMana > 0) deckMana.Should().Be(directMana, $"{name}'s factory gives its mana abilities; the binders must not add more");

        // Rule 702.92a. The deck binder supplies the trigger when the factory has not installed it.
        var printedAbilities = KeywordBinder.PrintedKeywords(entity!);
        var livingWeapon = printedAbilities.Any(kw => kw.Name == EquipmentEntry.LivingWeapon) ? 1 : 0;
        Abilities(deck).OfType<TriggeredAbility>().Count(a => a.KeywordName == EquipmentEntry.LivingWeapon)
            .Should().Be(livingWeapon);
        var directLivingWeapon = Abilities(direct).OfType<TriggeredAbility>().Count(a => a.KeywordName == EquipmentEntry.LivingWeapon);
        directLivingWeapon.Should().BeLessThanOrEqualTo(livingWeapon);

        if (deck is Creature)
            PrintedKeywordsGuardTests.NumberedInstancesMatch(printedAbilities, deck.Abilities).Should().BeTrue();
        Abilities(deck).Count(CountedFactoryAbility).Should().Be(
            Abilities(direct).Count(CountedFactoryAbility) + livingWeapon - directLivingWeapon,
            $"{name} must keep its factory abilities and get its printed living weapon trigger once");
    }

    private static bool CountedFactoryAbility(object ability) =>
        ability is not IManaAbility and not KeywordAbility and not ProtectionAbility { FromCardData: true }
        && (ability is not TriggeredAbility { KeywordName: { } keyword } || !KeywordTriggers.RequiresValue(keyword));

    [Fact]
    public void DeckBinderReconcilesNumberedInstancesWithoutCountingLayerSixGrants()
    {
        using var game = new TestGame();
        var context = game.Services;
        var printed = new CardEntity
        {
            Name = "Numbered keyword fixture",
            TypeLine = "Creature",
            Power = "1",
            Toughness = "1",
            OracleText = "Bushido 1",
        };
        var bearer = game.Place(game.Alice, (Permanent)DeckCardShellBuilder.Build(printed));
        KeywordBinder.Bind(bearer, printed, game.Alice, context.Effects);
        var entity = new CardEntity { OracleText = "Bushido 1\nBushido 2, Bushido 2", Keywords = "[\"Bushido\"]" };
        var grant = AbilityEffects.Gains(bearer, GrantedAbility.Keyword("Bushido", 2));
        context.Effects.Register(grant);
        var before = context.Triggers.RegisteredCount;
        // Seed a surplus numeric trigger as well as an intrinsic marker with the wrong value.
        bearer.AddAbility(KeywordTriggers.Build("Bushido", bearer, game.Alice, 1));
        bearer.AddAbility(new KeywordAbility("Bushido", bearer, game.Alice, 9));

        for (var i = 0; i < 2; i++)
        {
            KeywordBinder.Bind(bearer, entity, game.Alice, context.Effects);
            var granted = context.Effects.GrantedAbilityObjects(bearer, includeCopied: false);
            PrintedKeywordsGuardTests.NumberedInstancesMatch(KeywordBinder.PrintedKeywords(entity),
                bearer.Abilities.Where(a => granted?.Contains(a) != true)).Should().BeTrue();
            bearer.Abilities.OfType<TriggeredAbility>().Where(t => t.KeywordValue == 2).Should().HaveCount(3);
            context.Triggers.RegisteredCount.Should().Be(before + 2);
        }
    }

    [Fact]
    public void DeckBuild_RegistersEachOfThorOdinsonsPrintedKeywords()
    {
        const string name = "Thor Odinson";
        using var game = new TestGame();
        var card = game.Game.CreateCard(game.Alice, name);
        var printed = PrintedKeywords(Repo.GetByName(name)!);
        printed.Count(k => k == "prowess").Should().Be(2);
        WrongKeywordCounts(Keywords(card), printed, printed).Should().BeEmpty();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void KeywordCountGuard_RejectsDroppingOrAddingOnePrintedInstance(int copies)
    {
        var printed = new[] { "prowess", "prowess" };
        WrongKeywordCounts(Enumerable.Repeat("prowess", copies).ToArray(), printed, printed)
            .Should().Equal("prowess");
    }

    private static IReadOnlyList<string> PrintedKeywords(CardEntity entity)
    {
        var keywords = PrintedKeywordLines.Parse(entity.OracleText).Select(k => k.Name.ToLowerInvariant()).ToList();
        // CR 702.33b: the two prices joined by “and/or” are separate instances on one printed line.
        if (PrintedCastCosts.OracleKickers(entity).Count() == 2)
            return [.. keywords.Where(keyword => keyword != "kicker"), "kicker", "kicker"];
        return keywords;
    }

    private static IEnumerable<string> WrongKeywordCounts(
        IReadOnlyList<string> built, IReadOnlyList<string> required, IReadOnlyList<string> printed)
    {
        foreach (var keyword in built.Union(required))
        {
            var copies = built.Count(k => k == keyword);
            if (copies < required.Count(k => k == keyword) || copies > Math.Max(1, printed.Count(k => k == keyword)))
                yield return keyword;
        }
    }

    // CR 304.4, 307.4, 712.11b. A card with an instant or sorcery front face never enters the battlefield.
    private static IEnumerable<string> EnteringNames => NamedCardFactory.ContextEntryPointNames.Where(name =>
    {
        var front = Repo.GetByName(name)!.TypeLine.Split(" // ")[0];
        return !front.Contains("Instant", StringComparison.Ordinal) && !front.Contains("Sorcery", StringComparison.Ordinal);
    });

    public static TheoryData<string> EnteringContextNames() => new(EnteringNames);

    public static TheoryData<string, ZoneType> ContextNamesByDestination()
    {
        var data = new TheoryData<string, ZoneType>();
        foreach (var n in EnteringNames)
            foreach (var z in Destinations())
                data.Add(n, z);
        return data;
    }

    public static TheoryData<ZoneType> DestinationCases() => new(Destinations());

    private static IEnumerable<ZoneType> Destinations() =>
        Enum.GetValues<ZoneType>().Where(zone => zone is not (ZoneType.Battlefield or ZoneType.None));

    /// <summary>
    /// The lifetime rule (CardBuildContext): what a card registers while on
    /// the battlefield is gone once it leaves, for every destination, whether
    /// the move goes through the ZoneService or straight through the zones
    /// (the 300-odd direct moves in effects). Every service, the rules
    /// registries included, must be back at its registrations from before the
    /// card entered; entering again registers again (CR 400.7).
    /// </summary>
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(ContextNamesByDestination))]
    public void EnterThenLeave_LeavesEveryServiceAsBeforeEntering(string name, ZoneType destination)
    {
        using var game = new TestGame();
        game.UseRiotCounterForUnscriptedEntry();
        var owner = game.Alice;
        var s = game.Services;
        var card = game.Place(owner, name, ZoneType.Library);
        PlaceAuraBearers(game, card);
        var before = Counts(s, card);

        game.MoveOntoBattlefield(owner, card);
        card.Zone.Should().Be(ZoneType.Battlefield, $"{name} must enter before its registrations can be checked");
        card.ActiveBattlefieldRegistrations.Should().Be(card.BattlefieldRegistrationCount,
            $"{name} makes its battlefield registrations as it enters");
        var onBattlefield = Counts(s, card);

        s.Zones.MoveCard(card, ZoneType.Battlefield, destination, owner);
        // CR 614.6, 614.12: a permanent that exiles whatever would go to a graveyard takes itself there too.
        var exilesItself = GraveyardExileClause.Parse(EmbeddedCardRepository.Shared.GetByName(name)?.OracleText)
            is { Object: "card or token" or "card" or "permanent", Scope: not GraveyardScope.Opponents };
        card.Zone.Should().Be(destination == ZoneType.Graveyard && exilesItself ? ZoneType.Exile : destination);
        Counts(s, card).Should().BeEquivalentTo(before,
            $"{name} leaving the battlefield for the {destination} must undo what it registered there");

        // A direct move (no ZoneService, no CardMovedEvent) is undone the same way.
        // A card that enters as a copy of a card in a graveyard may choose itself there (CR 614.12a), which registers a
        // copy; this entry declines, to compare like with like.
        if (destination == ZoneType.Graveyard && EmbeddedCardRepository.Shared.GetByName(name)?.OracleText?
                .Contains("copy of", StringComparison.Ordinal) == true)
            game.Script(owner).QueueFromPile(_ => null);
        game.MoveOntoBattlefield(owner, card);
        card.Zone.Should().Be(ZoneType.Battlefield);
        Counts(s, card).Should().BeEquivalentTo(onBattlefield,
            $"{name} must restore its registrations once when it enters again from {destination}");
        owner.Zones.Battlefield.RemoveCard(card);
        owner.Zones.Graveyard.AddCard(card);
        Counts(s, card).Should().BeEquivalentTo(before,
            $"{name} moved off the battlefield directly must undo what it registered there");
    }

    [Theory]
    [MemberData(nameof(DestinationCases))]
    public void DeckBuiltReplacement_AppliesOnceOnEachEntry(ZoneType destination)
    {
        using var game = new TestGame();
        var owner = game.Alice;
        var card = game.Enter(owner, "Boon Reflection");

        AssertLifeGain(2);
        game.Services.Zones.MoveCard(card, ZoneType.Battlefield, destination, owner);
        AssertLifeGain(1);
        game.Services.Zones.MoveCard(card, destination, ZoneType.Battlefield, owner);
        AssertLifeGain(2);

        void AssertLifeGain(int expected)
        {
            var before = owner.LifeTotal;
            Fx.GainLife(owner, 1);
            (owner.LifeTotal - before).Should().Be(expected, "CR 614.5 applies each replacement exactly once");
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(EnteringContextNames))]
    public void ControlChange_RedoesTheRegistrations(string name)
    {
        var (game, card, s, owner) = BuiltInLibrary(name);
        var before = Counts(s, card);
        game.MoveOntoBattlefield(owner, card);
        var onBattlefield = Counts(s, card);

        ((Card)card).ChangeController(s.Players().First(p => !ReferenceEquals(p, owner)));
        Counts(s, card).Should().BeEquivalentTo(onBattlefield,
            $"{name} under a new controller holds the same registrations, made again (CR 108.4)");

        s.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Graveyard, owner);
        Counts(s, card).Should().BeEquivalentTo(before);
    }

    private static (TestGame Game, ICard Card, GameServices Services, Player Owner) BuiltInLibrary(string name)
    {
        // Not disposed here: the game's scope stays on the calling test.
        var game = new TestGame();
        game.UseRiotCounterForUnscriptedEntry();
        var owner = game.Alice;
        var services = game.Services;
        var card = game.Game.CreateCard(owner, name);
        PlaceAuraBearers(game, card);
        game.Place(owner, card, ZoneType.Library);
        return (game, card, services, owner);
    }

    private static void PlaceAuraBearers(TestGame game, ICard card)
    {
        if (card is not Enchantment { IsAura: true }) return;
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Grizzly Bears");
        // CR 303.4f-g. With no legal host the Aura would stay in its previous zone.
        if (AuraEnchant.Clause(Repo.GetByName(card.Name)?.OracleText) == "tapped creature")
            creature.Tap();
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Swamp");
        game.Place(game.Alice, "Mind Stone");
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard); // "enchant creature card in a graveyard"
    }

    private static object Counts(GameServices s, ICard card) => new
    {
        Replacements = s.Replacements.Count,
        // The card's own triggered abilities that work in the zone it is in
        // are registered there by design (CR 603.6d: Prized Amalgam's
        // graveyard trigger; CR 603.10a: Flagstones of Trokair's "put into a
        // graveyard from the battlefield", active in the graveyard to look
        // back); everything else must be undone. On the battlefield nothing is
        // subtracted, so what it registers there is counted.
        Triggers = s.Triggers.RegisteredCount
            - card.Abilities.OfType<ITriggeredAbility>().Count(a => card.Zone != ZoneType.Battlefield && a.ActiveZones.Contains(card.Zone)),
        // Each typed graveyard registration adds one effect while its source is there.
        // Subtract the declared count so a missing effect or a leaked duplicate still fails.
        Effects = s.Effects.EffectCount - ((Card)card).BattlefieldRegistrationsMade.Count(entry =>
            card.Zone == ZoneType.Graveyard && entry.Zone == ZoneType.Graveyard)
            - (card.Zone == ZoneType.Graveyard ? ((Card)card).AbilitiesOfEveryFace.OfType<ConditionalSelfGrant>()
                .Count(grant => ((Card)card).HasStaticSelfGrant(grant) && grant.WorksFrom(ZoneType.Graveyard)) : 0),
        AttackRestrictions = s.AttackRestrictions.Active.Count,
        Handlers = ((EventBus)s.EventBus).HandlerCount,
        Casting = CastingRestrictions.RegistrationCount,
        Activation = ActivatedAbilityRestrictions.RestrictionCount,
        TriggerSuppressions = s.Triggers.SourceSuppressionCount,
        Battlefield = ((Card)card).ActiveBattlefieldRegistrations,
    };

    private static (ICard Card, GameServices Services) Built(string name, bool deckPath)
    {
        var game = new TestGame();
        var owner = game.Alice;
        var services = game.Services;
        var card = deckPath
            ? game.Game.CreateCard(owner, name)
            : NamedCardFactory.TryCreate(name, new CardBuildContext(owner, Repo.GetByName(name), services))!;
        // The deck path binds a context-built card's triggers to its zone (CR 603.6);
        // bind the factory-only card the same way so the counts compare like for like.
        if (!deckPath) services.Triggers.BindCard(card);
        card.Should().NotBeNull();
        return (card, services);
    }

    private static object Counts(GameServices s) => new
    {
        Replacements = s.Replacements.Count,
        Triggers = s.Triggers.RegisteredCount,
        Effects = s.Effects.EffectCount,
        AttackRestrictions = s.AttackRestrictions.Active.Count,
        Handlers = ((EventBus)s.EventBus).HandlerCount,
    };

    private static IReadOnlyList<string> Keywords(ICard card)
        => card.Abilities.OfType<KeywordAbility>().Select(k => k.Keyword.ToLowerInvariant()).ToList();

    private static IReadOnlyList<object> Abilities(ICard card) => card.Abilities.Cast<object>().ToList();
}
