using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed partial class ArastaInAGameTests
{
    internal const string Arasta = "Arasta of the Endless Web";
    private const string Commander = "Ghalta, Primal Hunger";
    private const string Instant = "Lightning Bolt";
    private const string Sorcery = "Rampant Growth";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = OpponentSpellSpiderPartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EveryReadingCreatesThePrintedSpiderForAnOpposingSpell(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Fact]
    public async Task TheAuditRejectsChangesToTheOpponentCastAndReachSpider()
    {
        var proof = new TriggeredLineProof();
        var claim = new TriggeredLineFamily().LinesOf(Arasta)
            .Single(line => proof.PartitionOf(line.Reading) == Partition);
        var runner = ProofRunner.For(proof);
        var mutations = runner.Mutations(claim.Reading).Cast<LineReading>().ToArray();
        mutations.Should().Contain(reading => TriggeredLineProof.Line(reading).Contains("token with flying", StringComparison.Ordinal));
        mutations.Should().Contain(reading => TriggeredLineProof.Line(reading).Contains("casts an instant and sorcery spell", StringComparison.Ordinal));
        foreach (var mutant in mutations)
            (await runner.Kills(claim.Reading, mutant)).Should().BeTrue(mutant.Parameters);
    }

    private sealed class Game : TriggeredPartitionGame
    {
        internal override string Id => Partition;
        internal override Task Play(TestGame game, TriggeredAbilityDef? frame) => Baseline(game, frame);
        internal override Task PlayCard(TestGame game, Table table, string card) => Verify(game, table.You, table.Put(card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("an opponent casts", "a player casts", StringComparison.Ordinal);
            yield return line.Replace("instant or sorcery", "instant and sorcery", StringComparison.Ordinal);
            yield return line.Replace("1/2", "2/2", StringComparison.Ordinal);
            yield return line.Replace("1/2", "1/3", StringComparison.Ordinal);
            yield return line.Replace("green Spider", "white Spider", StringComparison.Ordinal);
            yield return line.Replace("green Spider", "green Bird", StringComparison.Ordinal);
            yield return line.Replace("a 1/2 green Spider creature token", "two 1/2 green Spider creature tokens", StringComparison.Ordinal);
            yield return line.Replace("with reach", "with flying", StringComparison.Ordinal);
            yield return line.Replace(" with reach", "", StringComparison.Ordinal);
        }
    }

    internal static async Task Baseline(TestGame game, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature("Spider fixture", "", 3, 5);
        if (frame is not null) definition.WithAbility(frame);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        await Verify(game, game.Alice, source);
    }

    internal static async Task Verify(TestGame game, Player you, Permanent source)
    {
        var foe = game.Players.First(player => player != you);
        await CastSpell(game, you, Instant, "R", you);
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();
        await CastSpell(game, foe, "Sol Ring", "1");
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();
        await CastAndVerify(game, foe, you, source, Instant, "R", foe);
        await CastAndVerify(game, foe, you, source, Sorcery, "1G");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APlayersGameCastsThePrintedCardAndCreatesTheSpiderBeforeTheOpposingSpell(int seats)
    {
        var repo = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Arasta], repo, seats).Should().BeEmpty();
        DeckCheck.Problems([new(Commander, 1, IsCommander: true), new(Arasta, 1), new("Forest", 98)],
            [], GameFormat.Commander, repo, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: [Arasta, .. Enumerable.Repeat("Forest", 98)], Commanders: [Commander]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        var source = (Permanent)you.Zones.Library.CardsView.Single(card => card.Name == Arasta);
        game.Services.Zones.MoveCard(source, ZoneType.Library, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "2GG");
        (await game.CastAsync(you, source)).Should().BeTrue();
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.HasEffectiveKeyword("Reach").Should().BeTrue();
        await CastAndVerify(game, game.Alice, you, source, Instant, "R", game.Alice);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition, Wording = "an opponent")]
    public async Task EachOfTheOtherTwoSeatsCanCastAQualifyingSpell()
    {
        using var game = new TestGame(carol: new());
        var source = Put(game, game.Carol, Arasta);
        await CastAndVerify(game, game.Alice, game.Carol, source, Instant, "R", game.Alice);
        await CastAndVerify(game, game.Bob, game.Carol, source, Sorcery, "1G");
        Spiders(game.Carol).Should().HaveCount(2);
        Spiders(game.Alice).Should().BeEmpty();
        Spiders(game.Bob).Should().BeEmpty();
    }

    [Fact]
    public async Task AnAllyAndTheControllerAreNotOpponentsAndAnArtifactIsNotAQualifyingSpell()
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 1).Add(1, 1).Add(2, 2).Add(3, 2);
        using var game = new TestGame(carol: new(), dave: new(), seatTeams: teams);
        var source = Put(game, game.Alice, Arasta);
        await CastSpell(game, game.Bob, Instant, "R", game.Bob);
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();

        await CastSpell(game, game.Alice, Sorcery, "1G");
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();

        await CastSpell(game, game.Carol, "Sol Ring", "1");
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();
        Spiders(game.Alice).Should().BeEmpty();

        await CastAndVerify(game, game.Players[3], game.Alice, source, Instant, "R", game.Players[3]);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task AnAnnouncementUsesTheSourcesCurrentControllerAndAStackedFiringKeepsThatController()
    {
        using var game = new TestGame(carol: new());
        var source = Put(game, game.Alice, Arasta);
        var stolen = ControlEffects.Gain(source, game.Bob);
        game.Services.Effects.Register(stolen);
        await CastSpell(game, game.Bob, Instant, "R", game.Bob);
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();
        var spell = await CastSpell(game, game.Alice, Instant, "R", game.Alice);
        await StackFiring(game, game.Alice, game.Bob, source);
        game.Services.Effects.Unregister(stolen);
        source.Controller.Should().BeSameAs(game.Alice);
        await game.ResolveAsync();
        spell.Zone.Should().Be(ZoneType.Graveyard);
        AssertSpider(Spiders(game.Bob).Should().ContainSingle().Which, game.Bob);
        Spiders(game.Alice).Should().BeEmpty();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ACopiedArastaUsesItsOwnControllerToRecognizeAnOpponent()
    {
        using var game = new TestGame();
        var original = Put(game, game.Bob, Arasta);
        var copy = Assert.Single(TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones));
        await CastAndVerify(game, game.Bob, game.Alice, copy, Instant, "R", game.Bob);
        Spiders(game.Bob).Should().BeEmpty();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TheFiringCreatesTheSpiderEvenWhenArastaLeavesAndTheSpellIsCountered()
    {
        using var game = new TestGame();
        var source = Put(game, game.Alice, Arasta);
        var spell = await CastSpell(game, game.Bob, Instant, "R", game.Bob);
        var original = Assert.IsType<StackSpell>(game.Services.Stack.Top);
        await StackFiring(game, game.Bob, game.Alice, source);
        game.Leave(source, ZoneType.Exile);
        var answer = game.Place(game.Alice, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Alice, "UU");
        (await game.CastAsync(game.Alice, answer, original)).Should().BeTrue();
        await game.ResolveAsync();
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.LifeTotal.Should().Be(20);
        AssertSpider(Spiders(game.Alice).Should().ContainSingle().Which, game.Alice);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task ATokenDoublerAppliesToTheOneFiringAndBothTokensHaveReach()
    {
        using var game = new TestGame();
        var source = Put(game, game.Alice, Arasta);
        Put(game, game.Alice, "Anointed Procession");
        await CastSpell(game, game.Bob, Instant, "R", game.Bob);
        await StackFiring(game, game.Bob, game.Alice, source);
        await game.ResolveAsync();
        Spiders(game.Alice).Should().HaveCount(2).And.OnlyContain(token => token.HasEffectiveKeyword("Reach"));
        foreach (var token in Spiders(game.Alice)) AssertSpider(token, game.Alice);
    }

    [Fact]
    public async Task PuttingACopyOfTheSpellDirectlyOnTheStackDoesNotTriggerAgain()
    {
        using var game = new TestGame();
        var source = Put(game, game.Alice, Arasta);
        var casts = game.Record<SpellCastEvent>();
        await CastSpell(game, game.Bob, Instant, "R", game.Bob);
        game.Script(game.Bob).QueueTargets([game.Bob]);
        await SpellCopier.PushCopyOfTopSpellAsync(game.Services.Stack, game.Services.Stack.Top!,
            AgentDecisions.Of(game.Script(game.Bob)), game.Context(game.Bob), game.Bob);
        game.Services.Stack.GetAll().OfType<StackSpell>().Should().HaveCount(2).And.ContainSingle(spell => spell.IsCopy);
        casts.Should().ContainSingle();
        await StackFiring(game, game.Bob, game.Alice, source);
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(14);
        AssertSpider(Spiders(game.Alice).Should().ContainSingle().Which, game.Alice);
    }

    [Fact]
    public async Task TheCreatedSpidersReachLetsItBlockAndKillAnAttackingFlyer()
    {
        using var game = new TestGame(bob: new(Deck: ScenarioKit.Library));
        var source = Put(game, game.Alice, Arasta);
        await CastAndVerify(game, game.Bob, game.Alice, source, Instant, "R", game.Bob);
        var spider = Spiders(game.Alice).Should().ContainSingle().Which;
        var flyer = Put(game, game.Bob, "Faerie Seer");
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(flyer, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new(spider, flyer)]));
        var blocks = game.Record<CreatureBlocksEvent>();
        await game.RunTurnAsync(game.Bob);
        flyer.Zone.Should().Be(ZoneType.Graveyard);
        spider.Zone.Should().Be(ZoneType.Battlefield);
        blocks.Should().ContainSingle(block => block.Blocker == spider && block.BlockedAttacker == flyer);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task StackedFiringsResolveIndependentlyInTheForkAndLiveGame()
    {
        using var game = new TestGame(carol: new());
        var source = Put(game, game.Alice, Arasta);
        await CastSpell(game, game.Bob, Instant, "R", game.Bob);
        var firing = await StackFiring(game, game.Bob, game.Alice, source);
        var fork = SandboxGame.From(game.Players, new GameRandom(101), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        var restored = Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top);
        restored.SourceObject.Should().Be(firing.SourceObject);
        var forkYou = fork.State.PlayerFor(game.Alice);
        restored.Controller.Should().BeSameAs(forkYou);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        AssertSpider(Spiders(forkYou).Should().ContainSingle().Which, forkYou);
        Spiders(game.Alice).Should().BeEmpty();
        await game.ResolveAsync();
        AssertSpider(Spiders(game.Alice).Should().ContainSingle().Which, game.Alice);
    }

    [Theory]
    [InlineData("Station\n3+ | ")]
    [InlineData("When this creature enters, it gains “")]
    public void AScopedOrGrantedOccurrenceIsNotTheOrdinaryBattlefieldTrigger(string prefix)
    {
        const string line = "Whenever an opponent casts an instant or sorcery spell, create a 1/2 green Spider creature token with reach.";
        var text = prefix + line + (prefix.EndsWith('“') ? "”" : "");
        var card = new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = text };
        var family = new TriggeredLineFamily();
        PrintedLines.Of(card).Where(printed => printed.Number > 0)
            .Should().NotContain(printed => family.Read(card, printed.RecordText) != null);
    }

    internal static Permanent[] Spiders(Player player) => player.Zones.Battlefield.CardsView
        .OfType<Permanent>().Where(card => card.IsToken && card.GetEffectiveSubtypes().Contains(CardSubtype.Spider)).ToArray();

    internal static void AssertSpider(Permanent token, Player owner)
    {
        token.Owner.Should().BeSameAs(owner);
        token.Controller.Should().BeSameAs(owner);
        token.IsToken.Should().BeTrue();
        token.Name.Should().Be("Spider Token");
        token.GetEffectiveSubtypes().Should().BeEquivalentTo([CardSubtype.Spider]);
        token.GetEffectiveColors().Should().BeEquivalentTo([ManaColor.Green]);
        (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be((1, 2));
        token.HasEffectiveKeyword("Reach").Should().BeTrue();
        token.HasEffectiveKeyword("Flying").Should().BeFalse();
    }

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static async Task<ICard> CastSpell(TestGame game, Player caster, string name, string mana, params object[] targets)
    {
        game.SetTurn(caster);
        var spell = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, mana);
        (await game.CastAsync(caster, spell, targets)).Should().BeTrue();
        return spell;
    }

    private static async Task CastAndVerify(TestGame game, Player caster, Player you, Permanent source,
        string name, string mana, params object[] targets)
    {
        var before = Spiders(you);
        var spell = await CastSpell(game, caster, name, mana, targets);
        await StackFiring(game, caster, you, source);
        Spiders(you).Should().Equal(before);
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(caster));
        spell.Zone.Should().Be(ZoneType.Stack);
        var tokens = Spiders(you);
        tokens.Should().HaveCount(before.Length + 1);
        AssertSpider(tokens.Except(before).Should().ContainSingle().Which, you);
        await game.ResolveAsync();
        Spiders(you).Should().Equal(tokens);
    }

    private static async Task<TriggeredAbility> StackFiring(TestGame game, Player caster, Player you, Permanent source)
    {
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0)));
        firing.Controller.Should().BeSameAs(you);
        firing.SourceObject.Should().Be(source.Ref);
        firing.TargetRequests.Should().BeEmpty();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(caster,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context(caster));
        return Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
    }
}
