using System.Text.Json;
using Majik.Bot;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class EquipmentProtectionInAGameTests
{
    private const string Blade = "Protection fixture";
    private const string Pair = "white and from black";
    private static readonly StaticBonusFamily Family = new();

    [Theory]
    [InlineData("white and from black")]
    [InlineData("red and from blue")]
    [InlineData("instants and from sorceries")]
    [InlineData("Dragons and from multicolored")]
    public void PairedLineRoundTripsAndWritesAStaticAbility(string pair)
    {
        var card = new CardEntity
        {
            Name = Blade, TypeLine = "Artifact — Equipment", Layout = "normal", ManaCost = "{3}",
            OracleText = Line(pair) + "\nEquip {2}",
        };
        var reading = Family.Read(card, Line(pair)).Should().BeOfType<LineReading>().Which;
        Family.TryRender(reading).Should().Be(Line(pair));
        Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
        var generated = DefinitionGenerator.Generate(card).Card.Should().BeOfType<GeneratedCard>().Which;
        DefinitionSource.Write(generated).Should().Contain("Selector.AttachedTo").And.Contain("PtFormula.Of(2, 2)")
            .And.Contain($"(\"{pair.Split(" and from ")[0]}\")").And.Contain($"(\"{pair.Split(" and from ")[1]}\")");
    }

    [Theory]
    [InlineData("white and black")]
    [InlineData("white or from black")]
    [InlineData("white and from white")]
    [InlineData("white and from the chosen color")]
    [InlineData("each color except green")]
    [InlineData("all colors")]
    [InlineData("everything")]
    [InlineData("all colors and from white")]
    public void OtherProtectionShapesAreLeftUnread(string phrase)
    {
        var card = new CardEntity { Name = Blade, TypeLine = "Artifact — Equipment", OracleText = Line(phrase) };
        Family.Read(card, Line(phrase)).Should().BeNull();
    }

    [Fact]
    public void EachColorRoundTripsAsOnePrintedGrant()
    {
        const string line = "Equipped creature gets +2/+2 and has protection from each color.";
        var card = new CardEntity { Name = Blade, TypeLine = "Artifact — Equipment", OracleText = line };
        var reading = Family.Read(card, line).Should().BeOfType<LineReading>().Which;
        Family.TryRender(reading).Should().Be(line);
        Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachColorStopsTargetsDamageBlockingAndAttachments(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        var sword = Place(game);
        await Equip(game, sword, host);
        StaticBonusProof.Stats(host).Should().Be((5, 7));
        host.Abilities.OfType<ProtectionAbility>().Select(p => p.Qualities.Single()).Should().Equal(
            new ProtectionQuality.OfColor(ManaColor.White), new ProtectionQuality.OfColor(ManaColor.Black));
        sword.AttachedTo.Should().BeSameAs(host);

        game.SetTurn(game.Bob);
        await CheckSources(game, host, [ManaColor.White], protectedFrom: true);
        await CheckSources(game, host, [ManaColor.Black], protectedFrom: true);
        await CheckSources(game, host, [ManaColor.White, ManaColor.Black], protectedFrom: true);
        await CheckSources(game, host, [], protectedFrom: false);

        var wrath = await ScenarioKit.Cast(game, game.Bob, "Wrath of God", "2WW");
        await game.ResolveAsync();
        wrath.Zone.Should().Be(ZoneType.Graveyard);
        host.Zone.Should().Be(ZoneType.Graveyard, "the white sweep does not target or deal damage");
    }

    [Fact]
    public async Task AnotherPrintedPairProtectsFromRedAndBlueButAllowsWhite()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var host = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        await Equip(game, Place(game, "red and from blue"), host);
        game.SetTurn(game.Bob);

        await CheckSources(game, host, [ManaColor.Red], protectedFrom: true);
        await CheckSources(game, host, [ManaColor.Blue], protectedFrom: true);
        await CheckSources(game, host, [ManaColor.White], protectedFrom: false);
    }

    [Fact]
    public void ProtectionQueriesAddNoAllocationsWhenTheBoardHasNoGrants()
    {
        using var game = Table.New();
        var creatures = Enumerable.Range(0, 100)
            .Select(_ => (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host)).ToArray();
        var source = IntrinsicColorProtectionInAGameTests.Source(game, game.Bob, [ManaColor.White]);
        var protectedCount = 0;
        AllocationMeasurement.MeasureBytes(() =>
        {
            protectedCount = 0;
            foreach (var creature in creatures)
                if (Protection.IsProtectedFrom(creature, source)) protectedCount++;
        }).AtMost(0);

        creatures.Should().OnlyContain(creature => creature.Abilities.Count == 0);
        protectedCount.Should().Be(0);
    }

    [Theory]
    [InlineData(ManaColor.White)]
    [InlineData(ManaColor.Black)]
    public async Task AnAuraAndAnEquipmentFallOffAndARecoloredSwordUnattaches(ManaColor color)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var host = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        var aura = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Pacifism", "1W", host);
        await game.ResolveAsync();
        Recolor(game, aura, color);
        aura.AttachedTo.Should().BeSameAs(host);

        var other = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(CardDefinition.Artifact("Other Equipment", "{0}")
            .WithSubtypes(CardSubtype.Equipment).WithColorIndicator(color).Build(), game.Bob));
        other.AttachTo(host);
        var sword = Place(game);
        await Equip(game, sword, host);
        aura.Zone.Should().Be(ZoneType.Graveyard);
        other.Zone.Should().Be(ZoneType.Battlefield);
        other.AttachedTo.Should().BeNull();
        sword.AttachedTo.Should().BeSameAs(host, "the Sword is colorless");

        Recolor(game, sword, color);
        game.CheckStateBasedActions();
        sword.AttachedTo.Should().BeNull("the Sword itself now matches one of its granted protections");
        StaticBonusProof.Stats(host).Should().Be((3, 5));
        host.Abilities.OfType<ProtectionAbility>().Should().BeEmpty();
    }

    [Fact]
    public async Task LayersAndTimestampsFollowTheAttachmentAcrossControllerChanges()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var sword = Place(game);
        var first = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        var second = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        using var scope = game.Game.EnterScope();

        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(first));
        await Equip(game, sword, first);
        first.Abilities.OfType<ProtectionAbility>().Should().HaveCount(2, "the grant has the later attachment timestamp");
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(first));
        first.Abilities.OfType<ProtectionAbility>().Should().BeEmpty();
        StaticBonusProof.Stats(first).Should().Be((5, 7), "layer 7c still applies");

        await Equip(game, sword, second);
        StaticBonusProof.Stats(first).Should().Be((3, 5));
        await Equip(game, sword, first);
        second.Abilities.OfType<ProtectionAbility>().Should().BeEmpty();
        first.Abilities.OfType<ProtectionAbility>().Should().HaveCount(2);

        sword.ChangeController(game.Bob);
        sword.AttachedTo.Should().BeSameAs(first);
        first.Abilities.OfType<ProtectionAbility>().Should().HaveCount(2);
        ScenarioKit.Leave(game, sword);
        first.Abilities.OfType<ProtectionAbility>().Should().BeEmpty();
        StaticBonusProof.Stats(first).Should().Be((3, 5));
    }

    [Fact]
    public async Task MovingTheSwordInResponseMakesTheRemovalTargetIllegal()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var host = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        var sword = Place(game);
        game.SetTurn(game.Bob);
        var removal = await ScenarioKit.Cast(game, game.Bob, "Doom Blade", "1B", host);
        removal.Zone.Should().Be(ZoneType.Stack);

        // CR 608.2b. An instant-speed attachment can give protection while removal is on the stack.
        sword.AttachTo(host);
        await game.ResolveAsync();
        host.Zone.Should().Be(ZoneType.Battlefield);
        removal.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>CR 113.7a, 608.2b, 702.16b. The ability is announced before the grant; its source's color is read as it
    /// resolves, or as the source last existed.</summary>
    [Theory]
    [InlineData(null, false, true)]
    [InlineData(null, true, true)]
    [InlineData(ManaColor.Green, false, false)]
    [InlineData(ManaColor.Green, true, false)]
    [InlineData(ManaColor.Blue, false, true)]
    [InlineData(ManaColor.Blue, true, true)]
    public async Task AnAbilityOnTheStackReadsItsSourcesColorOnResolution(ManaColor? becomes, bool leaves, bool stopped)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var host = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        var sword = Place(game, "red and from blue");
        var pinger = (Permanent)game.Place(game.Bob, "Prodigal Pyromancer");
        pinger.ClearSummoningSickness();
        game.SetTurn(game.Bob);
        (await game.ActivateAsync(game.Bob, pinger.Abilities.OfType<ActivatedAbility>().Single(), host)).Should().BeTrue();

        sword.AttachTo(host);
        if (becomes is { } color) Recolor(game, pinger, color);
        if (leaves) game.Leave(pinger, ZoneType.Graveyard);
        await game.ResolveAsync();

        host.MarkedDamage.Should().Be(stopped ? 0 : 1);
    }

    [Fact]
    public async Task ABlockDeclaredBeforeProtectionStaysInCombat()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var attacker = Table.Of(game).Put(StaticBonusLinesInAGameTests.Host);
        var sword = Place(game);
        var blockedBy = IntrinsicColorProtectionInAGameTests.Source(game, game.Bob, [ManaColor.White]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            sword.AttachTo(attacker);
            return PriorityAction.Pass;
        });

        var combat = await KeywordLines.Fight(game, game.Alice, [attacker], (blockedBy, attacker));

        combat.Blocked(blockedBy, attacker).Should().BeTrue();
        blockedBy.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.LifeTotal.Should().Be(20);
        combat.Damage.Should().NotContain(hit => hit.Source == blockedBy);
    }

    [Fact]
    public async Task ATokenCopyAndAForkEachBindTheirOwnPair()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var first = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        var second = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        var original = Place(game);
        await Equip(game, original, first);
        using var scope = game.Game.EnterScope();
        var copy = TokenFactory.CreateCopies(original, game.Alice, 1, game.Services.Zones).Single();
        copy.AttachedTo.Should().BeNull();
        await Equip(game, copy, second);
        second.Abilities.OfType<ProtectionAbility>().Should().HaveCount(2);

        var fork = SandboxGame.From(game.Players, new GameRandom(19), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        using (fork.Driver.Open())
        {
            var branchSword = (Permanent)fork.State.CardMap[copy.InstanceId];
            var branchHost = (Permanent)fork.State.CardMap[second.InstanceId];
            branchSword.AttachedTo.Should().BeSameAs(branchHost);
            branchHost.Abilities.OfType<ProtectionAbility>().Should().HaveCount(2);
            branchSword.Unattach();
            branchHost.Abilities.OfType<ProtectionAbility>().Should().BeEmpty();
        }

        copy.AttachedTo.Should().BeSameAs(second);
        second.Abilities.OfType<ProtectionAbility>().Should().HaveCount(2);
        first.Abilities.OfType<ProtectionAbility>().Should().HaveCount(2);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReplayRestoresTheAttachmentAndBothProtections(int seats)
    {
        const int seed = 70216;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var game = table.Facade;
        var sword = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Blade);
        var host = (Permanent)table.In(table.Alice, ZoneType.Battlefield, StaticBonusLinesInAGameTests.Host);
        table.KeepOpeningHands = true;
        table.PreferTargets.Add(host.InstanceId);
        GameSnapshot? saved = null;
        string? fingerprint = null;
        var activated = false;
        table.Observe = _ =>
        {
            if (saved is not null || sword.AttachedTo != host) return;
            saved = game.SaveSnapshot();
            fingerprint = StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        };
        await table.RunAsync(prompt =>
        {
            if (activated || prompt.LegalActions?.ActivatableAbilities.FirstOrDefault(a =>
                    a.PermanentInstanceId == sword.InstanceId) is not { } offer) return null;
            activated = true;
            return new ActivateAbilityCommand(sword.InstanceId, offer.AbilityId);
        });
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var replayedSword = replay.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(p => p.Name == Blade);
        var replayedHost = replayedSword.AttachedTo.Should().BeOfType<Creature>().Which;
        replayedHost.InstanceId.Should().Be(host.InstanceId);
        StaticBonusProof.Stats(replayedHost).Should().Be((5, 7));
        replayedHost.Abilities.OfType<ProtectionAbility>().Select(p => p.Quality).Should().Equal("white", "black");
        StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount).Should().Be(fingerprint);

        LiveTable Position()
        {
            var alice = new Seat(Battlefield: [StaticBonusLinesInAGameTests.Host, "Wastes", "Wastes"]);
            var live = seats == 2 ? LiveTable.Create(alice, new Seat())
                : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
            var equipment = (Permanent)DefinitionBuild.Build(Definition(Pair), live.Alice);
            live.Facade.Place(live.Alice, equipment, ZoneType.Battlefield);
            return live;
        }
    }

    [Fact]
    public async Task ThePairEndsWhenTheEquipmentOwnerLeaves()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var host = (Permanent)game.Place(game.Alice, StaticBonusLinesInAGameTests.Host);
        var sword = Place(game, owner: game.Carol);
        sword.AttachTo(host);
        host.Abilities.OfType<ProtectionAbility>().Should().HaveCount(2);
        _ = game.Game.ConcedeWhenNextChecked(game.Carol);

        await game.ResolveAsync();

        game.Carol.HasLost.Should().BeTrue();
        host.Abilities.OfType<ProtectionAbility>().Should().BeEmpty();
        StaticBonusProof.Stats(host).Should().Be((3, 5));
    }

    [Theory]
    [InlineData(true, "Doom Blade", "1B")]
    [InlineData(false, "Doom Blade", "1B")]
    [InlineData(true, "Swords to Plowshares", "W")]
    [InlineData(false, "Swords to Plowshares", "W")]
    public async Task BotsEquipAttackPastMatchingBlockersAndFindAnotherRemovalTarget(bool client, string name, string mana)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var sword = Place(game);
        var attacker = Table.Of(game).Put(StaticBonusLinesInAGameTests.Host);
        var white = IntrinsicColorProtectionInAGameTests.Source(game, game.Bob, [ManaColor.White]);
        var black = IntrinsicColorProtectionInAGameTests.Source(game, game.Bob, [ManaColor.Black]);
        var other = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        other.Tap();
        game.Bob.SetLifeTotal(5);
        // The engine's bot pays no activation from untapped lands yet (board item 348966503).
        if (client)
        {
            game.Place(game.Alice, "Wastes");
            game.Place(game.Alice, "Wastes");
        }
        else game.AddMana(game.Alice, "2");

        var you = Bot(game.Alice);
        game.SetAgent(game.Alice, you);
        var equip = (await you.ChoosePriorityActionAsync(game.Context(game.Alice)))
            .Should().BeOfType<PriorityAction.ActivateAbility>().Which;
        equip.Ability.Source.Should().BeSameAs(sword);
        (await game.ActAsync(game.Alice, equip)).Should().BeTrue();
        await game.ResolveAsync();
        sword.AttachedTo.Should().BeSameAs(attacker);

        var attack = await you.DeclareAttackersAsync(game.Context(game.Alice), [attacker]);
        attack.Attackers.Should().ContainSingle(a => a.Attacker == attacker && Equals(a.DefendingPlayerOrPlaneswalker, game.Bob));
        Protection.IsProtectedFrom(attacker, white).Should().BeTrue();
        Protection.IsProtectedFrom(attacker, black).Should().BeTrue();

        var foe = Bot(game.Bob);
        game.SetTurn(game.Bob);
        game.SetAgent(game.Bob, foe);
        var removal = game.Place(game.Bob, name, ZoneType.Hand);
        game.AddMana(game.Bob, mana);
        (await game.CastAsync(game.Bob, removal)).Should().BeTrue();
        var spell = game.Services.Stack.Top.Should().BeAssignableTo<Majik.Core.Spells.Spell>().Which;
        spell.ChosenTargets.Should().ContainSingle().Which.Should().BeSameAs(other);
        await game.ResolveAsync();
        attacker.Zone.Should().Be(ZoneType.Battlefield);

        IPlayerAgent Bot(Player player) => client ? BotSeat.Create(player, "Default", 1, "heuristic") : new HeuristicBotAgent();
    }

    private static async Task CheckSources(TestGame game, Permanent host, ManaColor[] colors, bool protectedFrom)
    {
        var source = IntrinsicColorProtectionInAGameTests.Source(game, game.Bob, colors);
        CombatDeclarationRules.LegalBlocks([host], [source], game.Services.Effects)
            .GetValueOrDefault(source, []).Contains(host).Should().Be(!protectedFrom);
        DamageFunnel.Deal(host, 1, source, bus: game.Services.Replacements).Should().Be(protectedFrom ? 0 : 1);

        var definition = CardDefinition.Instant("Targeting witness", "{0}").WithSpell(new SpellDef(
            Seq.Of(TargetSpec.CreaturePermanent), new EffectDef.ModifyPt(new Affected.Target(0),
                new QuantityDef.Fixed(0), new QuantityDef.Fixed(1), DurationDef.UntilEndOfTurn)));
        foreach (var color in colors) definition.WithColorIndicator(color);
        var spell = game.Place(game.Bob, (Card)DefinitionBuild.Build(definition.Build(), game.Bob), ZoneType.Hand);
        var asked = false;
        var script = game.Script(game.Bob);
        script.OtherTargets = request =>
        {
            asked = true;
            request.LegalCandidates.Contains(host).Should().Be(!protectedFrom);
            return [source];
        };
        (await game.CastAsync(game.Bob, spell)).Should().BeTrue();
        asked.Should().BeTrue();
        await game.ResolveAsync();
        script.OtherTargets = null;
    }

    private static string Line(string pair) => $"Equipped creature gets +2/+2 and has protection from {pair}.";

    private static CardDefinition Definition(string pair)
    {
        var row = new CardEntity { Name = Blade, TypeLine = "Artifact — Equipment", OracleText = Line(pair) };
        var reading = Family.Read(row, Line(pair)).Should().BeOfType<LineReading>().Which;
        var definition = CardDefinition.Artifact(Blade, "{3}").WithSubtypes(CardSubtype.Equipment);
        foreach (var ability in Family.Define(reading)!) definition.WithAbility(ability);
        return definition.WithAbility(new EquipDef("{2}")).Build();
    }

    private static Permanent Place(TestGame game, string pair = Pair, Player? owner = null)
    {
        owner ??= game.Alice;
        return game.Place(owner, (Permanent)DefinitionBuild.Build(Definition(pair), owner));
    }

    private static async Task Equip(TestGame game, Permanent sword, Permanent host)
    {
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, sword.Abilities.OfType<EquipActivatedAbility>().Single(), host)).Should().BeTrue();
        await game.ResolveAsync();
        game.CheckStateBasedActions();
    }

    private static void Recolor(TestGame game, Permanent card, ManaColor color) =>
        game.Services.Effects.Register(ColorEffects.SetColors(card, Selector.Source, [color]));
}
