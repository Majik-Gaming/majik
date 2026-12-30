using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 205.3i, 305.6–7. Test against the printed types, since both layer readers can agree on the same mistake.</summary>
[Trait("Category", "Guard")]
[OwnCardRows("how each land interacts with type setters in both entry orders, including copies, payment and restoration")]
public sealed class LandRetypingInAGameTests
{
    private const string Planet = "Shore Leave Planet";
    private const string Magus = "Magus of the Moon";
    private const string Harbinger = "Harbinger of the Seas";

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, playersGame: true);
        game.SetTurn(game.Alice);
        return game;
    }

    [Theory]
    [InlineData(2, "Balloon")]
    [InlineData(4, "Tentacle")]
    public async Task ATokenOnlyCreatureTypeCanBeChosenAndMatchesChangeling(int seats, string type)
    {
        using var game = Table(seats);
        var changeling = (Permanent)game.Place(game.Bob, "Universal Automaton");
        game.Script(game.Alice).QueueChoice(options =>
            [options.OfType<CreatureTypeOption>().Single(o => o.Name == type)]);
        var engineer = await ScenarioKit.Cast(game, game.Alice, "Plague Engineer", "2B");
        await game.ResolveAsync();
        CreatureTypes.ChosenFor(engineer).Should().Be(type);
        changeling.Zone.Should().Be(ZoneType.Graveyard);
    }

    public static IEnumerable<object[]> Pairs()
    {
        foreach (var row in AbilityCatalog.Pool())
        {
            if (row.IsAnotherPrinting || !row.TypeLine.Contains(" — ", StringComparison.Ordinal)) continue;
            var face = TypeLineParser.Parse(row.TypeLine.Split(" // ")[0]);
            if (!face.Subtypes.Any(t => t is CardSubtype.Cave or CardSubtype.Planet or CardSubtype.Sphere)
                || CardRecords.Judge(row, CardRecords.All.GetValueOrDefault(row.Name)) is not null) continue;
            foreach (var seats in new[] { 2, 4 })
            foreach (var setter in new[] { Magus, Harbinger, "Sea's Claim", "Spreading Seas" })
            {
                yield return [seats, row.Name, setter, false];
                // An Aura spell needs a land to target (CR 303.4a).
                if (setter is Magus or Harbinger) yield return [seats, row.Name, setter, true];
            }
        }
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task OnlyTheNewLandTypeRemains(int seats, string name, string setter, bool setterFirst)
    {
        using var game = Table(seats);
        var land = (Land)game.Place(game.Alice, name, ZoneType.Hand);
        var printed = TypeLineParser.Parse(EmbeddedCardRepository.Shared.GetByName(name)!.TypeLine);
        var type = setter == Magus ? CardSubtype.Mountain : CardSubtype.Island;
        if (!setterFirst) await Play();
        var source = await Set(game, setter, land);
        if (setterFirst) await Play();

        if (name is Planet or "The Surgical Bay")
            land.IsTapped.Should().Be(!setterFirst, "the entry replacement is lost before entering, but existing taps stay (CR 614.12)");
        Types(game, land, type);
        foreach (var original in printed.Subtypes) Matches(original).Should().BeFalse();
        foreach (var super in printed.Supertypes) land.HasEffectiveSupertype(super).Should().BeTrue();
        Mana(game.Game, land).Should().Equal(setter == Magus ? "R" : "U");
        Rules.Domain.CountTypes(game.Alice).Should().Be(1);

        if (land.IsTapped) land.Untap();
        var ability = Payment.AbilitiesOf(land, game.Services.Effects).Single();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeTrue();
        (game.Alice.ManaPool.Red, game.Alice.ManaPool.Blue).Should().Be(setter == Magus ? (1, 0) : (0, 1));
        ScenarioKit.Leave(game, source);
        Types(game, land, printed.Subtypes.ToArray());
        foreach (var original in printed.Subtypes) Matches(original).Should().BeTrue();
        Rules.Domain.CountTypes(game.Alice).Should().Be(0);

        bool Matches(CardSubtype subtype) => LiveDefinition.Matches(ObjectFilter.Is(subtype),
            new LiveScope(land, game.Alice, game.Services.Effects), land);

        async Task Play()
        {
            (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land))).Should().BeTrue();
            await game.ResolveAsync();
        }
    }

    private static async Task<Card> Set(TestGame game, string name, Permanent land)
    {
        var source = await ScenarioKit.Cast(game, game.Alice, name, name switch
        {
            Magus => "2R", Harbinger => "1UU", "Sea's Claim" => "U", _ => "1U",
        }, name is Magus or Harbinger ? [] : [land]);
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        return source;
    }

    private static void Types(TestGame game, Permanent land, params CardSubtype[] expected)
    {
        game.Services.Effects.EffectiveSubtypes(land).Should().BeEquivalentTo(expected);
        game.Services.Effects.Compute(land).Subtypes.Should().BeEquivalentTo(expected);
        LayerShadow.ViewOf(game.Game)[land.Ref].Subtypes.Should().BeEquivalentTo(expected);
    }

    private static IEnumerable<string> Mana(Majik.Core.Game.Game game, Permanent land) =>
        Payment.AbilitiesOf(land, game.Services.Effects).Select(a => a.ManaGenerated.ToString());

    public static IEnumerable<object[]> Copies() =>
        from seats in new[] { 2, 4 }
        from setter in new[] { Magus, Harbinger }
        from copier in new[] { "Mirage Mirror", "Impossible Man" }
        from setterFirst in new[] { true, false }
        select new object[] { seats, setter, copier, setterFirst };

    [Theory]
    [MemberData(nameof(Copies))]
    public async Task CopiedPlanetRegainsItsAbilityUntilCleanup(int seats, string setter, string copier, bool setterFirst)
    {
        using var game = Table(seats);
        var planet = (Permanent)game.Place(game.Game.PlayersAsSetUp[seats - 1], Planet);
        var copy = (Permanent)game.Place(game.Alice, copier);
        if (!setterFirst) await Copy();
        var source = await Set(game, setter, planet);
        if (setterFirst) await Copy();

        foreach (var land in new[] { planet, copy })
        {
            CopyEffects.CopiableValuesOf(land).Spec.Values.Subtypes.Should().Equal(CardSubtype.Planet);
            Types(game, land, setter == Magus ? CardSubtype.Mountain : CardSubtype.Island);
            land.Abilities.OfType<ActivatedAbility>().Should().BeEmpty();
            Mana(game.Game, land).Should().Equal(setter == Magus ? "R" : "U");
        }

        ScenarioKit.Leave(game, source);
        foreach (var land in new[] { planet, copy })
        {
            Types(game, land, CardSubtype.Planet);
            Mana(game.Game, land).Should().Equal("U");
            land.Abilities.OfType<ActivatedAbility>().Should().ContainSingle();
        }
        await game.RunTurnAsync(game.Alice);
        copy.GetEffectiveSubtypes().Should().NotContain(CardSubtype.Planet);
        Mana(game.Game, copy).Should().BeEmpty();
        Types(game, planet, CardSubtype.Planet);

        async Task Copy()
        {
            game.AddMana(game.Alice, copier == "Mirage Mirror" ? "2" : "2U");
            (await game.ActivateAsync(game.Alice, copy.Abilities.OfType<ActivatedAbility>().Single(), planet)).Should().BeTrue();
            await game.ResolveAsync();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASetterRemovesOnlyLandTypesAndTextAndAnAdditionKeepsTheRest(int seats)
    {
        using var game = Table(seats);
        var wastes = (Permanent)game.Place(game.Alice, "Wastes");
        var land = (Permanent)game.Place(game.Alice, "Urza's Cave");
        var arbor = (Permanent)game.Place(game.Alice, "Dryad Arbor");
        game.Services.Effects.Register(AbilityEffects.Grant(arbor, "Flying"));
        var magus = await Set(game, Magus, land);
        Types(game, wastes);
        wastes.HasEffectiveSupertype(CardSupertype.Basic).Should().BeTrue();
        Mana(game.Game, wastes).Should().Equal("C");
        Types(game, arbor, CardSubtype.Dryad, CardSubtype.Mountain);
        arbor.HasEffectiveKeyword("Flying").Should().BeTrue();
        Types(game, land, CardSubtype.Mountain);
        Rules.Domain.CountTypes(game.Alice).Should().Be(1);

        var leyline = await ScenarioKit.Cast(game, game.Alice, "Leyline of the Guildpact", "GGGG");
        await game.ResolveAsync();
        Types(game, land, CardSubtype.Plains, CardSubtype.Island, CardSubtype.Swamp, CardSubtype.Mountain, CardSubtype.Forest);
        Rules.Domain.CountTypes(game.Alice).Should().Be(5);
        ScenarioKit.Leave(game, magus);
        Types(game, land, CardSubtype.Urzas, CardSubtype.Cave, CardSubtype.Plains, CardSubtype.Island,
            CardSubtype.Swamp, CardSubtype.Mountain, CardSubtype.Forest);
        ScenarioKit.Leave(game, leyline);
        Types(game, land, CardSubtype.Urzas, CardSubtype.Cave);
        Types(game, arbor, CardSubtype.Dryad, CardSubtype.Forest);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATriggeredManaAbilityReadsTheTypeTheLandHasWhenTapped(int seats)
    {
        using var game = Table(seats);
        var land = (Permanent)game.Place(game.Alice, "Bayou");
        game.Place(game.Alice, "Vernal Bloom");

        await Tap("G");
        game.Alice.ManaPool.Green.Should().Be(2);

        land.Untap();
        game.Alice.EmptyManaPool();
        var aura = await Set(game, "Sea's Claim", land);
        game.Alice.EmptyManaPool();

        await Tap("U");
        game.Alice.ManaPool.Blue.Should().Be(1);
        game.Alice.ManaPool.Green.Should().Be(0);

        land.Untap();
        game.Alice.EmptyManaPool();
        ScenarioKit.Leave(game, aura);
        await Tap("G");
        game.Alice.ManaPool.Green.Should().Be(2);

        async Task Tap(string mana)
        {
            var ability = Payment.AbilitiesOf(land, game.Services.Effects).Single(a => a.ManaGenerated.ToString() == mana);
            (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RemovingTheSetterInAForkLeavesTheOriginalPaymentIntact(int seats)
    {
        using var game = Table(seats);
        var land = (Permanent)game.Place(game.Alice, Planet);
        var source = await Set(game, Magus, land);
        var fork = SandboxGame.From(game.Game.Players, new GameRandom(7), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        using (fork.Driver.Open())
        {
            var there = (Permanent)fork.State.CardMap[land.InstanceId];
            Mana(fork.Game, there).Should().Equal("R");
            there.GetEffectiveSubtypes().Should().Equal(CardSubtype.Mountain);
            fork.Game.Services.Zones.MoveCard(fork.State.CardMap[source.InstanceId], ZoneType.Battlefield, ZoneType.Graveyard);
            there.GetEffectiveSubtypes().Should().Equal(CardSubtype.Planet);
            Mana(fork.Game, there).Should().Equal("U");
            there.Abilities.OfType<ActivatedAbility>().Should().ContainSingle();
        }

        Types(game, land, CardSubtype.Mountain);
        Mana(game.Game, land).Should().Equal("R");
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        (await game.CastAsync(game.Alice, bolt, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();
        land.IsTapped.Should().BeTrue();
        game.Bob.LifeTotal.Should().Be(17);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SaveAndReplayShowTheCurrentLandAndManaAndRestoreThePrintedAbility(int seats)
    {
        const int seed = 356826811;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        table.KeepOpeningHands = true;
        using var live = table.Facade;
        GameSnapshot? saved = null;
        await table.RunAsync(table.InMain(() =>
        {
            Check(live);
            saved = live.SaveSnapshot();
            return null;
        }));
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();

        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!,
            () => Position().Facade, facade => facade.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var prompt = await Next();
        while (prompts.Reader.TryRead(out var later)) prompt = later;
        Check(replay);
        var source = replay.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == Magus);
        var bolt = replay.Alice.Zones.Hand.CardsView.Single(c => c.Name == "Lightning Bolt");
        for (var step = 0; source.Zone == ZoneType.Battlefield; step++)
        {
            step.Should().BeLessThan(32);
            GameCommand command = step == 0 ? LiveTable.Cast(bolt)
                : prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) ? new ChooseTargetsCommand([source.InstanceId])
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : new PassPriorityCommand();
            await replay.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next();
        }
        source.Zone.Should().Be(ZoneType.Graveyard);
        Snapshot(replay).Tapped.Should().BeTrue("the Planet paid for the spell that killed Magus");
        Snapshot(replay).Subtypes.Should().Equal("Planet");
        Snapshot(replay).ProducedManaColors.Should().Be("U");
        replay.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == Planet)
            .Abilities.OfType<ActivatedAbility>().Should().ContainSingle();

        Task<PromptDto> Next() => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        LiveTable Position()
        {
            var alice = new Seat(Hand: ["Lightning Bolt"], Battlefield: [Magus, Planet]);
            return seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        }

        static CardSnapshotDto Snapshot(GameFacade facade) =>
            facade.GetState().Players[0].Battlefield.Cards!.Single(c => c.Name == Planet);

        static void Check(GameFacade facade)
        {
            Snapshot(facade).Subtypes.Should().Equal("Mountain");
            Snapshot(facade).ProducedManaColors.Should().Be("R");
        }
    }

    [Fact]
    public async Task TheFiveConvertedCardsPlayTogetherInASeededBotGame()
    {
        using var game = new TestGame(carol: new(), dave: new(), seed: 3057);
        var bots = game.Players.Select((seat, index) => new BotPlayerAgent(seat,
            new BotConfig("Default", RandomSeed: 3057 + index, PrioritySearchEnabled: false))).ToArray();
        for (var i = 0; i < bots.Length; i++)
        {
            var player = game.Players[i];
            var bot = bots[i];
            game.Script(player).OtherTargets = request =>
                bot.ChooseTargetsAsync(game.Context(player), request).GetAwaiter().GetResult();
            game.Place(player, "Bayou");
            game.Place(player, "Forest");
            for (var draw = 0; draw < (player == game.Alice ? 8 : 3); draw++)
                game.Place(player, draw % 2 == 0 ? "Forest" : "Grizzly Bears", ZoneType.Library);
        }

        using var faults = EngineDiagnostics.Collect();
        await Cast(0, Harbinger, "1UU");
        await Cast(1, Magus, "2R");
        await Cast(2, "Sea's Claim", "U");
        await Cast(3, "Spreading Seas", "1U");
        await Cast(0, "Leyline of the Guildpact", "GGGG");

        for (var i = 0; i < bots.Length; i++) game.SetAgent(game.Players[i], bots[i]);
        await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 24).WaitAsync(HangGuard.Bound);
        faults.Faults.Should().BeEmpty();
        game.Players.Should().ContainSingle(seat => !seat.HasLost);

        async Task Cast(int seat, string name, string mana)
        {
            var player = game.Players[seat];
            game.SetTurn(player);
            var source = (Permanent)await ScenarioKit.Cast(game, player, name, mana);
            await game.ResolveAsync();
            source.Zone.Should().Be(ZoneType.Battlefield);
            if (source.HasSubtype(CardSubtype.Aura))
            {
                source.AttachedTo.Should().NotBeNull();
                source.AttachedTo!.Controller.Should().NotBeSameAs(player);
            }
        }
    }

    // CR 303.4a, 305.7: one set type takes from the land, several types or an addition give it colors.
    [Theory]
    [InlineData("Lush Growth", true)]
    [InlineData("Nylea's Presence", true)]
    [InlineData("Sea's Claim", false)]
    [InlineData("Evil Presence", false)]
    public async Task ABotEnchantsItsOwnLandOnlyWhereTheAuraHelpsIt(string name, bool own)
    {
        foreach (var clientBot in new[] { false, true })
        {
            using var game = Table(2);
            foreach (var land in new[] { "Forest", "Island", "Swamp", "Forest" }) game.Place(game.Alice, land);
            foreach (var land in new[] { "Bayou", "Mountain" }) game.Place(game.Bob, land);
            var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            foreach (var player in game.Players)
            {
                IPlayerAgent bot = clientBot ? BotSeat.Create(player, "Default", 1, "heuristic") : new HeuristicBotAgent();
                game.SetAgent(player, bot);
            }

            await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 3).WaitAsync(HangGuard.Bound);

            aura.AttachedTo.Should().NotBeNull();
            aura.AttachedTo!.Controller.Should().BeSameAs(own ? game.Alice : game.Bob);
        }
    }

    [Theory]
    [InlineData("Promising Vein", "Urza's Cave")]
    [InlineData(Planet, "Risa")]
    [InlineData("The Surgical Bay", "The Dross Pits")]
    public async Task TheSecondSearchChoiceMustShareALandType(string first, string second)
    {
        using var game = new TestGame(new TestSeat(Deck: [first, second, "Island"]), new TestSeat());
        var definition = CardDefinition.Artifact("Search", "{0}").WithAbility(new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.TapSelf()), Seq<TargetSpec>.Empty,
            new EffectDef.SearchForLands(ObjectFilter.Is(CardType.Land), FoundLandsGo.OntoTheBattlefieldTapped)
            {
                Count = 2, UpTo = true, ShareALandType = true,
            }, TimingDef.AnyTime)).Build();
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        game.Script(game.Alice).QueueLibraryPick(offered => offered.Single(c => c.Name == first));
        game.Script(game.Alice).QueueLibraryPick(offered => offered.Single());
        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();
        game.Script(game.Alice).LibraryPicksSeen.Should().HaveCount(2);
        game.Script(game.Alice).LibraryPicksSeen[1].Candidates.Select(c => c.Name).Should().Equal(second);
    }
}
