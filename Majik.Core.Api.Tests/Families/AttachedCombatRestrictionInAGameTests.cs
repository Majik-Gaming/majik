using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(EnchantCreatureFamily.FamilyName)]
[CatalogOwner(typeof(EnchantCreatureFamily))]
public sealed class AttachedCombatRestrictionInAGameTests
{
    private const string ForbidsAttackAndBlock = "Enchanted creature;attack or block";
    private const string ForbidsBlock = "Enchanted creature;block";
    private static readonly StaticCombatRestrictionFamily CombatFamily = new();

    /// <summary>The common game plays the unrestricted enchant line. Player Auras and Auras that
    /// limit which permanents they can enchant still use the games that exercise those limitations.</summary>
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        if (PermanentBanGame.AuraLine(row) is { } ban && name != "Bound in Gold")
            return PermanentBanGame.PlayAura(name, ban, Variant.Plain);
        if (CreatureAuraEnchantGame.Selects(row)) return CreatureAuraEnchantGame.Play(row);
        if (QuotedLiveGrantGames.EnchantsNoncreature(row)) return QuotedLiveGrantGames.CastOnNoncreature(row);
        if (StaticBearerGame.EnchantsNoncreature(row)) return StaticBearerGame.CastOnNoncreature(row);
        if (AttachedAnimationInAGameTests.Enchants(row)) return AttachedAnimationInAGameTests.CastOnAnArtifact(name, 2);
        if (AttackedPlayerRewardsInAGameTests.Selects(row)) return AttackedPlayerRewardsInAGameTests.PlayEnchantLine(name);
        if (ControllerAuraCardsInAGameTests.Selects(row)) return ControllerAuraCardsInAGameTests.Play(name);
        if (ReanimationAuraCardGames.Reanimates(row)) return ReanimationAuraCardGames.PlayEnchantLine(name);
        if (StaticCountBonusInAGameTests.Enchants(row)) return StaticCountBonusInAGameTests.CastAura(row, 2);
        if (StaticDoesNotUntapProofTests.Enchants(row)) return StaticDoesNotUntapProofTests.CastAura(row);
        if (EnchantsALand(row)) return PlayLandAura(row);
        if (row.Name == "Bound in Gold")
            return new DeckCardBehaviour.BoundInGoldInAGameTests().CastOnANoncreaturePermanent_ItsActivatedAbilityCannotBeActivated("Expedition Map");
        throw new InvalidOperationException($"No enchant game targets what {name} enchants.");
    });

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    internal static bool Selects(CardEntity card) => PermanentBanGame.AuraLine(card) is not null
        && NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        || CreatureAuraEnchantGame.Selects(card)
        || QuotedLiveGrantGames.EnchantsNoncreature(card)
        || StaticBearerGame.EnchantsNoncreature(card)
        || AttachedAnimationInAGameTests.Enchants(card)
        || AttackedPlayerRewardsInAGameTests.Selects(card)
        || ControllerAuraCardsInAGameTests.Selects(card)
        || ReanimationAuraCardGames.Reanimates(card)
        || StaticCountBonusInAGameTests.Enchants(card)
        || StaticDoesNotUntapProofTests.Enchants(card)
        || EnchantsALand(card) || card.Name == "Bound in Gold";

    internal static bool IsProvedHere(string name) => HasNamedGame(name)
        || HasHostRestriction(name, ForbidsAttackAndBlock)
        || HasHostRestriction(name, ForbidsBlock);

    internal static bool ProvesAttachedCombatRestriction(CardEntity card, PrintedLine line) => HasNamedGame(card.Name)
        || CombatFamily.Read(card, line) is { Parameters: ForbidsAttackAndBlock or ForbidsBlock }
        && IsProvedHere(card.Name);

    private static bool HasNamedGame(string name) => name is "Aqueous Form" or "Bound in Silence" or "Cloak of Mists"
        or "Detained by Legionnaires" or "Invisibility" or "Luminous Bonds" or "Pious Interdiction" or "Seeker";

    private static bool HasHostRestriction(string name, string restriction) =>
        EmbeddedCardRepository.Shared.GetByName(name) is { } card
        && CreatureAuraEnchantGame.HasOrdinaryDefinition(card)
        && NamedCardFactory.DeclaredDefinitionOf(name)?.Faces is [var face]
        && PrintedLines.Of(card).Any(line => CombatFamily.Read(card, line) is { } read
            && read.Parameters == restriction
            && CombatFamily.Define(read) is [var frame] && face.Abilities.Contains(frame));

    private static bool SupportsOnEntry(string name) =>
        EmbeddedCardRepository.Shared.GetByName(name) is { } row
        && PrintedLines.Of(row).Any(line => line.Text.StartsWith("When this Aura enters, support ", StringComparison.Ordinal));

    private const string EnchantForest = "Enchant Forest";
    private const string EnchantSwamp = "Enchant Swamp";

    internal static bool EnchantsALand(CardEntity card) => NamedCardFactory.DefinitionOf(card.Name) is not null
        && PrintedLines.Of(card).Any(line => line.Text is "Enchant land" or EnchantForest or EnchantSwamp);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Utopia Sprawl")]
    [InlineData("Market Festival")]
    [InlineData("Spreading Algae")]
    public Task ALandAura_EnchantsItsLandAndNothingElse(string name) =>
        PlayLandAura(EmbeddedCardRepository.Shared.GetByName(name)!);

    // CR 303.4a, 303.4c, 702.5a: cast on such a land, never on anything else, and gone when the land is.
    private static async Task PlayLandAura(CardEntity row)
    {
        // Supply the entry triggers' library and dungeon, and honour the whole-card seat count.
        using var game = Table.New(deck: ScenarioKit.Library);
        DungeonGameBoard.Arrange(game);
        var you = game.Alice;
        var forest = (Permanent)game.Place(you, "Forest");
        var swamp = (Permanent)game.Place(you, "Swamp");
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        var aura = (Permanent)game.Place(you, row.Name, ZoneType.Hand);
        var clause = PrintedLines.Of(row).First(line => line.Text is "Enchant land" or EnchantForest or EnchantSwamp).Text;
        Assert.Equal(clause != EnchantForest, AuraEnchant.CanEnchant(aura, swamp));
        Assert.Equal(clause != EnchantSwamp, AuraEnchant.CanEnchant(aura, forest));
        Assert.False(AuraEnchant.CanEnchant(aura, bear));
        var host = clause == EnchantSwamp ? swamp : forest;

        game.AddMana(you, row.ManaCost!.Replace("{", "").Replace("}", ""));
        game.Script(you).QueueTargets([host]);
        game.Script(you).QueueChoice(_ => [ManaColor.Green]);
        game.Script(you).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();
        Assert.True(await game.CastAsync(you, aura), string.Join(", ", game.Script(you).ActionsReversed));
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);

        game.Leave(host, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    [Fact]
    public void AnAuraWithAnotherProvedLineCanUseTheEnchantGame()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Elephant Guide")!;
        Assert.True(Selects(row));
    }

    [Fact]
    public void TheExactEnchantReadingUsesOnlyAnOrdinaryAuraParagraph()
    {
        var family = new EnchantCreatureFamily();
        var occurrences = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .SelectMany(card => PrintedLines.Of(card).Where(line => line.Text == EnchantCreatureFamily.Keyword)
                .Select(line => (Card: card, Line: line))).ToArray();
        var ordinary = occurrences.Where(entry => entry.Line.Face is null && entry.Card.Faces.Count == 0
            && entry.Card.Layout == "normal" && entry.Card.TypeLine.Contains("Aura", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(ordinary);
        Assert.Equal(ordinary.Select(entry => entry.Card.Name), occurrences
            .Where(entry => family.Read(entry.Card, entry.Line.RecordText) is not null).Select(entry => entry.Card.Name));
        Assert.Contains(occurrences, entry => entry.Line.Face is not null);
        var seeker = EmbeddedCardRepository.Shared.GetByName("Seeker")!;
        var reading = family.Read(seeker, "Enchant creature")!;
        Assert.Equal("Enchant creature", family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), seeker));
        Assert.Null(family.Read(seeker, "Enchant creature you control with flying"));
        Assert.Null(family.Read(seeker, "Enchant creature card in a graveyard"));
        Assert.Null(family.Read(seeker, "Enchant creature. Draw a card."));
        Assert.Null(family.Read(seeker, "Create a token with \"Enchant creature\"."));
        Assert.Null(family.Read(EmbeddedCardRepository.Shared.GetByName("Convulsing Licid"), "Enchant creature"));
        Assert.False(CardImplementation.IsPlayable("Convulsing Licid", out _));
    }

    [Theory]
    [InlineData("Bound in Silence", "2W", true, 0)]
    [InlineData("Detained by Legionnaires", "1W", true, 0)]
    [InlineData("Luminous Bonds", "2W", true, 0)]
    [InlineData("Pious Interdiction", "3W", true, 2)]
    [InlineData("Cloak of Mists", "1U", false, 0)]
    [InlineData("Invisibility", "UU", false, 0)]
    [InlineData("Seeker", "2WW", false, 0)]
    public async Task EveryPrintedLineWorksOnTheCardBuiltForAPlayer(string name, string cost, bool stopsCombat, int life)
    {
        foreach (var threeSeats in new[] { false, true })
        {
            using var game = new TestGame(alice: new(Deck: [name]), carol: threeSeats ? new() : null, playersGame: true);
            var source = (Permanent)Assert.Single(game.Alice.Zones.Library.GetCards());
            Assert.True(CardImplementation.IsPlayable(source, out var refusal), refusal);
            game.Services.Zones.MoveCard(source, ZoneType.Library, ZoneType.Hand);
            var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
            var challenger = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            host.ClearSummoningSickness();
            challenger.ClearSummoningSickness();
            var before = game.Alice.LifeTotal;

            // CR 303.4a, 702.5a: the built Aura targets the opposing creature, then enters attached.
            Permanent? hostAtEntry = null;
            game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (source.Zone == ZoneType.Battlefield && move.Card == source) hostAtEntry = source.AttachedTo as Permanent;
            });
            game.Alice.AddManaToPool(ManaCost.Parse(cost));
            Assert.True(await game.CastAsync(game.Alice, source, host));
            await game.ResolveAsync();
            if (life > 0) await game.ResolveAsync();
            Assert.Equal(ZoneType.Battlefield, source.Zone);
            Assert.Same(host, source.AttachedTo);
            Assert.Same(host, hostAtEntry);
            Assert.Equal(before + life, game.Alice.LifeTotal);

            Assert.Single(source.Abilities.OfType<KeywordAbility>(), x => x.Keyword == "Enchant creature");
            Assert.Single(source.Abilities.OfType<FrameBuildContext.StaticAbility>());
            Assert.Equal(life > 0 ? 1 : 0, source.Abilities.OfType<TriggeredAbility>().Count());

            // CR 508.1c, 509.1b: the effect changes only the current host.
            Assert.Equal(!stopsCombat, BlockLegality.CanAttack(host, out _));
            Assert.Equal(!stopsCombat, BlockLegality.CanBlock(host, challenger, out _));
            Assert.Equal(stopsCombat, BlockLegality.CanBlock(challenger, host, out _));
        }
    }

    private static bool StopsAttackingAndBlocking(string name) =>
        name is "Bound in Silence" or "Detained by Legionnaires" or "Luminous Bonds" or "Pious Interdiction"
        || HasHostRestriction(name, ForbidsAttackAndBlock);

    internal static async Task PlayReading(string name, Variant variant, bool omitLine = false, bool textRoute = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var stopsAttack = StopsAttackingAndBlocking(name);
        var stopsBlock = stopsAttack || HasHostRestriction(name, ForbidsBlock);
        var attacker = Put(game, table.You, "Hill Giant");
        var blocked = Put(game, table.Foe, "Grizzly Bears");
        var host = stopsBlock ? blocked : attacker;
        if (SupportsOnEntry(name))
        {
            game.Script(table.Owner).OtherTargets = _ => [];
            game.Script(table.You).OtherTargets = _ => [];
        }
        var aura = PlaceAura(game, table, name, host, textRoute);
        await game.ResolveAsync();
        if (omitLine) game.Services.Effects.Register(AbilityEffects.LoseAll(aura));

        // Defender is a keyword and Wall is a subtype (CR 613, 702.3). Seeker's two alternatives are independent.
        var allowed = name switch
        {
            "Invisibility" => new[] { Put(game, table.Foe, "Wall of Omens") },
            "Seeker" => new[] { Put(game, table.Foe, "Memnite"), Put(game, table.Foe, "Savannah Lions") },
            _ when stopsBlock => new[] { Put(game, table.Foe, "Runeclaw Bear") },
            _ => [],
        };
        if (name == "Invisibility")
        {
            game.Services.Effects.Register(AbilityEffects.LoseAll(allowed[0]));
            game.Services.Effects.Register(AbilityEffects.Grant(blocked, "Defender"));
        }
        if (stopsBlock) Assert.Equal(!stopsAttack, BlockLegality.CanAttack(host, out _));
        game.Services.Effects.Register(AbilityEffects.Grant(attacker, "MustBeBlockedByAllAble"));
        var request = BlockingRestrictionInAGameTests.Request(game, table.Foe, attacker);
        var hostile = new BlockPlan([new(blocked, attacker)]);
        Assert.Equal(!stopsBlock, request.Eligible.Contains(blocked));
        Assert.False(BlockingPairInAGameTests.Offers(game, attacker, blocked));
        Assert.NotNull(request.Check(hostile));
        Assert.Equal(allowed.Length, request.RequirementsToObey);
        var legalIds = allowed.Select(blocker => blocker.InstanceId).Order().ToArray();
        Assert.Equal(legalIds, request.Default.Blockers.Select(block => block.Blocker.InstanceId).Order());
        Assert.Equal(legalIds, request.Repair(hostile).Blockers.Select(block => block.Blocker.InstanceId).Order());
        Assert.Null(request.Check(request.Default));
        Assert.All(allowed, blocker => Assert.True(BlockingPairInAGameTests.Offers(game, attacker, blocker)));

        var bot = BotSeat.Create(table.Foe, "Attached restriction fixture", seed: 6247);
        var context = new GameContext(table.Foe, game.Players, table.You, game.Game.TurnNumber, StepStateType.DeclareBlockers,
            game.Services.Stack).Declaring(request);
        var plan = await bot.DeclareBlockersAsync(context, request.Attackers, request.Eligible);
        Assert.Null(request.Check(plan));
        Assert.DoesNotContain(plan.Blockers, block => block.Blocker == blocked);

        var defendingLife = table.Foe.LifeTotal;
        game.Script(table.You).QueueAttackers(new CombatPlan([new(attacker, table.Foe)]));
        game.Script(table.Foe).QueueBlockers(plan);
        if (!omitLine && aura.Abilities.OfType<TriggeredAbility>().Any(ability => ability.Definition is
            { Optional: true, When: TriggerDef.YourStep { Step: StepStateType.Upkeep }, Effect: EffectDef.GainLife }))
            game.Script(table.You).QueueYesNo(false);
        await game.RunTurnAsync(table.You);
        Assert.Equal(defendingLife - (allowed.Length == 0 ? 3 : 0), table.Foe.LifeTotal);
    }

    internal static Permanent PlaceAura(TestGame game, Table table, string name, Permanent host, bool textRoute)
    {
        var aura = textRoute
            ? (Permanent)new ScryfallCardFactory(EmbeddedCardRepository.Shared, effects: game.Services.Effects,
                triggers: game.Services.Triggers, eventBus: game.Services.EventBus, zones: game.Services.Zones).Create(name, table.Owner)
            : (Permanent)game.Place(table.Owner, name, ZoneType.Hand);
        if (textRoute) game.Place(table.Owner, aura, ZoneType.Hand);
        game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, table.Owner, auraEntry: AuraEntry.AttachedTo(host));
        if (table.Variant == Variant.Copy)
        {
            var token = Assert.Single(TokenFactory.CreateCopies(aura, table.You, zones: game.Services.Zones,
                auraEntry: AuraEntry.AttachedTo(host)));
            ScenarioKit.Leave(game, aura, ZoneType.Exile);
            aura = token;
        }
        else if (table.Variant == Variant.ControlChange) aura.ChangeController(table.You);
        Assert.Same(table.You, aura.Controller);
        Assert.Same(host, aura.AttachedTo);
        return aura;
    }

    [Theory]
    [InlineData("Luminous Bonds")]
    [InlineData("Invisibility")]
    [InlineData("Seeker")]
    public Task TheIndependentTextBuilderUsesTheSameRule(string name) => PlayReading(name, Variant.Plain, textRoute: true);

    [Fact]
    public async Task AurasFollowLiveHostsAndForksHaveTheirOwnLinks()
    {
        using var game = new TestGame(carol: new());
        var first = Put(game, game.Bob, "Grizzly Bears");
        var second = Put(game, game.Bob, "Runeclaw Bear");
        var attacker = Put(game, game.Alice, "Hill Giant");
        var source = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Luminous Bonds", "2W", first);
        await game.ResolveAsync();
        var effects = game.Services.Effects;
        // CR 613.1f, 613.11: the host's abilities are independent of a restriction imposed by its Aura.
        effects.Register(AbilityEffects.LoseAll(first));
        Assert.False(BlockLegality.CanAttack(first, out _));
        Assert.False(BlockLegality.CanBlock(first, attacker, effects));
        source.ChangeController(game.Carol);

        var fork = GameStateCloner.Clone(game.Players);
        var forkFirst = (Permanent)fork.CardMap[first.InstanceId];
        var forkSecond = (Permanent)fork.CardMap[second.InstanceId];
        var forkAura = (Permanent)fork.CardMap[source.InstanceId];
        using (fork.Players[0].Game!.EnterScope())
        {
            forkAura.AttachTo(forkSecond);
            Assert.False(BlockLegality.CanAttack(forkSecond, out _));
            Assert.True(BlockLegality.CanAttack(forkFirst, out _));
        }
        Assert.Same(first, source.AttachedTo);
        Assert.True(BlockLegality.CanAttack(second, out _));

        source.AttachTo(second);
        Assert.True(BlockLegality.CanAttack(first, out _));
        Assert.True(BlockLegality.CanBlock(first, attacker, effects));
        Assert.False(BlockLegality.CanAttack(second, out _));
        Assert.False(BlockLegality.CanBlock(second, attacker, effects));
        var loss = AbilityEffects.LoseAll(source);
        effects.Register(loss);
        Assert.True(BlockLegality.CanAttack(second, out _));
        effects.Unregister(loss);
        Assert.False(BlockLegality.CanAttack(second, out _));

        second.ChangeController(game.Carol);
        second.ClearSummoningSickness();
        Assert.False(BlockLegality.CanAttack(second, out _));
        Assert.False(BlockLegality.CanBlock(second, attacker, effects));
        ScenarioKit.Leave(game, source, ZoneType.Exile);
        Assert.True(BlockLegality.CanAttack(second, out _));
        Assert.True(BlockLegality.CanBlock(second, attacker, effects));
        game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, auraEntry: AuraEntry.AttachedTo(second));
        Assert.False(BlockLegality.CanAttack(second, out _));

        // CR 400.7, 704.5m: a returning Bear is a new object and the Aura goes to its owner's graveyard.
        ScenarioKit.Leave(game, second, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        game.Services.Zones.MoveCard(second, ZoneType.Exile, ZoneType.Battlefield);
        Assert.Null(source.AttachedTo);
        Assert.False(effects.HasRestriction(second, CombatRestriction.CannotAttack));
    }

    [Fact]
    public async Task AReturningCreatureDoesNotSatisfyTheAurasOriginalTarget()
    {
        using var game = new TestGame();
        var host = Put(game, game.Bob, "Grizzly Bears");
        var source = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Pious Interdiction", "3W", host);
        var life = game.Alice.LifeTotal;
        ScenarioKit.Leave(game, host, ZoneType.Exile);
        game.Services.Zones.MoveCard(host, ZoneType.Exile, ZoneType.Battlefield);
        await game.ResolveAsync();
        // CR 400.7, 608.2b: the new Bear does not satisfy the old target.
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Null(source.AttachedTo);
        Assert.Equal(life, game.Alice.LifeTotal);
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var creature = (Permanent)game.Place(player, name);
        creature.ClearSummoningSickness();
        return creature;
    }
}
