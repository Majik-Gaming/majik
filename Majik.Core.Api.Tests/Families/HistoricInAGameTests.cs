using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HistoricInAGameTests
{
    private const string Giants = "On the Shoulders of Giants";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DesynchronizationReturnsOnlyNonlandNonhistoricPermanents(int seats)
    {
        using var game = Seats(seats);
        var foe = game.Players[^1];
        var ordinary = Put(game, foe);
        var legend = game.Place(foe, "Isamaru, Hound of Konda");
        var artifact = game.Place(game.Alice, "Sol Ring");
        var saga = game.Place(foe, new Enchantment("Return fixture Saga", "{2}", subtypes: [CardSubtype.Saga]));
        var land = game.Place(game.Alice, "Forest");
        var spell = game.Place(game.Alice, "Desynchronization", ZoneType.Hand);

        await CannotBeCounteredGames.Cast(game, game.Alice, spell, "{2}{U}{U}");
        await game.ResolveAsync();

        foe.Zones.Hand.GetCards().Should().Contain(ordinary);
        foreach (var stays in new Card[] { legend, artifact, saga, land })
            stays.Zone.Should().Be(ZoneType.Battlefield, stays.Name);
    }

    [Theory]
    [InlineData("Tap all historic permanents.", true)]
    [InlineData("Tap all permanents that aren't historic.", false)]
    public async Task ATapSweepReadsHistoricAtResolution(string words, bool tapsHistoric)
    {
        using var game = Seats(2);
        var legend = (Permanent)game.Place(game.Bob, "Isamaru, Hound of Konda");
        var artifact = (Permanent)game.Place(game.Bob, "Sol Ring");
        var saga = game.Place(game.Bob, new Enchantment("Tap fixture Saga", "{2}", subtypes: [CardSubtype.Saga]));
        var gainsArtifact = Put(game, game.Bob);
        var ordinary = Put(game, game.Bob);
        var row = new CardEntity
        {
            Name = "Historic tap fixture", TypeLine = "Instant", Layout = "normal", ManaCost = "{U}", OracleText = words,
        };
        var generated = DefinitionGenerator.Generate(row);
        generated.Card.Should().NotBeNull();
        var spell = game.Place(game.Alice, DefinitionBuild.Build(generated.Card!.Definition, game.Alice), ZoneType.Hand);

        await CannotBeCounteredGames.Cast(game, game.Alice, spell, "{U}");
        game.Services.Effects.Register(TypeEffects.AddType(gainsArtifact, CardType.Artifact));
        await game.ResolveAsync();

        foreach (var historic in new Permanent[] { legend, artifact, saga, gainsArtifact })
            historic.IsTapped.Should().Be(tapsHistoric, historic.Name);
        ordinary.IsTapped.Should().Be(!tapsHistoric);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void EachHistoricQualityGivesFlyingToYourCreatures(int seats)
    {
        using var game = Seats(seats);
        var plain = Put(game, game.Alice);
        var legendary = Put(game, game.Alice);
        var artifact = Put(game, game.Alice);
        var saga = Put(game, game.Alice);
        var opponent = Put(game, game.Players[^1]);
        game.Services.Effects.Register(TypeEffects.AddSupertype(legendary, CardSupertype.Legendary));
        game.Services.Effects.Register(TypeEffects.AddType(artifact, CardType.Artifact, untilEndOfTurn: true));
        game.Services.Effects.Register(TypeEffects.AddType(saga, CardType.Enchantment));
        game.Services.Effects.Register(TypeEffects.AddSubtype(saga, CardSubtype.Saga));
        game.Services.Effects.Register(TypeEffects.AddType(opponent, CardType.Artifact));

        game.Place(game.Alice, Giants);

        legendary.HasEffectiveKeyword("Flying").Should().BeTrue();
        artifact.HasEffectiveKeyword("Flying").Should().BeTrue();
        saga.HasEffectiveKeyword("Flying").Should().BeTrue();
        plain.HasEffectiveKeyword("Flying").Should().BeFalse();
        opponent.HasEffectiveKeyword("Flying").Should().BeFalse();
        game.Services.Effects.Register(TypeEffects.AddType(plain, CardType.Artifact, untilEndOfTurn: true));
        plain.HasEffectiveKeyword("Flying").Should().BeTrue();
        game.Services.Effects.Register(TypeEffects.AddSupertype(artifact, CardSupertype.Legendary));
        game.Services.Effects.CountKeywordInstances(artifact, "Flying").Should().Be(1);
        game.Services.Effects.ExpireEndOfTurn();
        plain.HasEffectiveKeyword("Flying").Should().BeFalse();
        game.Services.Effects.CountKeywordInstances(artifact, "Flying").Should().Be(1);
        game.Services.Effects.Register(TypeEffects.RemoveSupertype(artifact, CardSupertype.Legendary));
        artifact.HasEffectiveKeyword("Flying").Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void FlightFollowsCopyTypesControlAndPresence(int seats)
    {
        using var game = Seats(seats);
        var source = (Permanent)game.Place(game.Alice, Giants);
        var legend = (Permanent)game.Place(game.Alice, "Isamaru, Hound of Konda");
        var copy = Put(game, game.Alice);
        CopyEffects.RegisterCopy(game.Services.Effects, copy, legend,
            except: new CopyExceptions(RemoveSupertypes: [CardSupertype.Legendary]));
        copy.HasEffectiveKeyword("Flying").Should().BeFalse();
        game.Services.Effects.Register(TypeEffects.AddType(copy, CardType.Artifact));
        copy.HasEffectiveKeyword("Flying").Should().BeTrue();

        var land = (Permanent)game.Place(game.Alice, "Boseiju, Who Endures");
        land.HasEffectiveKeyword("Flying").Should().BeFalse();
        game.Services.Effects.Register(TypeEffects.AddType(land, CardType.Creature));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(land, 2, 2));
        land.HasEffectiveKeyword("Flying").Should().BeTrue();

        var steal = ControlEffects.Gain(copy, game.Bob);
        game.Services.Effects.Register(steal);
        copy.HasEffectiveKeyword("Flying").Should().BeFalse();
        game.Services.Effects.Unregister(steal);
        copy.HasEffectiveKeyword("Flying").Should().BeTrue();

        using var scope = game.Game.EnterScope();
        var timestamp = source.Timestamp;
        PhaseGroups.Apply([source], []);
        copy.HasEffectiveKeyword("Flying").Should().BeFalse();
        PhaseGroups.Apply([], [source]);
        source.Timestamp.Should().Be(timestamp);
        copy.HasEffectiveKeyword("Flying").Should().BeTrue();

        var suppression = AbilityEffects.LoseAll(source);
        game.Services.Effects.Register(suppression);
        copy.HasEffectiveKeyword("Flying").Should().BeFalse();
        game.Services.Effects.Unregister(suppression);
        copy.HasEffectiveKeyword("Flying").Should().BeTrue();
        var duplicate = (Permanent)game.Place(game.Alice, "Glorious Anthem");
        CopyEffects.RegisterCopy(game.Services.Effects, duplicate, source);
        ScenarioKit.Leave(game, source);
        copy.HasEffectiveKeyword("Flying").Should().BeTrue();
        ScenarioKit.Leave(game, duplicate);
        copy.HasEffectiveKeyword("Flying").Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AControlledHistoricCreatureHittingAPlayerCreatesOneAssassin(int seats)
    {
        using var game = Seats(seats);
        var aya = (Permanent)game.Place(game.Alice, "Aya of Alexandria");
        aya.HasEffectiveKeyword("Menace").Should().BeTrue();
        var artifact = (Permanent)game.Place(game.Alice, "Steel Overseer");
        var plain = Put(game, game.Alice);
        var combat = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [aya, artifact, plain]);
        combat.Refused.Should().BeEmpty();
        game.Alice.LifeTotal.Should().Be(24, "Aya dealt four combat damage with lifelink");
        var assassins = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken).ToArray();
        assassins.Should().HaveCount(2, "only Aya and the artifact creature are historic");
        foreach (var token in assassins)
        {
            token.HasEffectiveKeyword("Menace").Should().BeTrue();
            token.HasSubtype(CardSubtype.Assassin).Should().BeTrue();
            (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be((1, 1));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GuardiansReturnOnlyAnotherHistoricPermanentYouControl(int seats)
    {
        using var game = Seats(seats);
        var target = (Permanent)game.Place(game.Alice, "Boseiju, Who Endures");
        var ordinary = Put(game, game.Alice);
        var theirs = (Permanent)game.Place(game.Bob, "Steel Overseer");
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueueYesNo(true);
        var guardians = await game.EnterAsync(game.Alice, "Guardians of Koilos");
        await game.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Hand);
        ordinary.Zone.Should().Be(ZoneType.Battlefield);
        theirs.Zone.Should().Be(ZoneType.Battlefield);
        guardians.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public void CountsTargetsAndEntryNounsUseTheSameCurrentCharacteristics()
    {
        using var game = Seats(2);
        var artifact = (Permanent)game.Place(game.Alice, "Steel Overseer");
        var plain = Put(game, game.Alice);
        var old = game.Place(game.Alice, "Boseiju, Who Endures", ZoneType.Graveyard);
        var historicSpell = game.Place(game.Alice, "Isildur's Fateful Strike", ZoneType.Graveyard);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Bob, "Steel Overseer", ZoneType.Graveyard);
        var context = game.Context(game.Alice);
        var view = new SelectorView(context, game.Alice);
        var scope = new LiveScope(null, game.Alice, game.Services.Effects);

        var graveyard = GraveyardTargetPhrase.Read("target historic card from your graveyard")!;
        TargetEvaluator.Candidates(graveyard, context, new TargetChooser(game.Alice)).Should().BeEquivalentTo([old, historicSpell]);
        var permanentCards = GraveyardTargetPhrase.Read("target historic permanent card from your graveyard")!;
        TargetEvaluator.Candidates(permanentCards, context, new TargetChooser(game.Alice)).Should().Equal(old);
        var countInGraveyard = CountNoun.Read("historic cards in your graveyard", plural: true)!;
        LiveDefinition.Evaluate(countInGraveyard, scope).Should().Be(2);

        var sweep = AffectedGroupFamily.ReadSweepGroup("all historic permanents you control")!;
        TargetEvaluator.SelectFrom(sweep.Filter, view).Should().Equal(artifact);
        var count = CountNoun.Read("historic permanents you control", plural: true)!;
        LiveDefinition.Evaluate(count, scope).Should().Be(1);
        var entrant = PermanentPhrase.Read("another nontoken historic permanent you control")!.Value;
        LiveDefinition.Matches(entrant.What, scope, plain).Should().BeFalse();

        game.Services.Effects.Register(TypeEffects.AddType(plain, CardType.Artifact));
        LiveDefinition.Matches(entrant.What, scope, plain).Should().BeTrue();
        LiveDefinition.Evaluate(count, scope).Should().Be(2);

        using var gameScope = game.Game.EnterScope();
        PhaseGroups.Apply([artifact], []);
        LiveDefinition.Evaluate(count, scope).Should().Be(1);
        TargetEvaluator.SelectFrom(sweep.Filter, view).Should().Equal(plain);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void TheLayerPredicateMakesOneAllocationFreeReadPerCandidate(int candidates)
    {
        var artifact = ObjectCharacteristics.Blank with { Types = [CardType.Artifact] };
        var rows = Enumerable.Range(0, candidates).Select(i => i % 2 == 0 ? artifact : ObjectCharacteristics.Blank).ToArray();
        static (int Visited, int Historic) Visit(ObjectCharacteristics[] rows)
        {
            var visited = 0;
            var matched = 0;
            foreach (var row in rows)
            {
                visited++;
                if (ObjectFilter.Historic.Matches(default!, default!, row)) matched++;
            }
            return (visited, matched);
        }

        var result = (Visited: 0, Historic: 0);
        var bytes = AllocationMeasurement.MinimumBytes(() => result = Visit(rows));
        result.Should().Be((candidates, (candidates + 1) / 2));
        bytes.Should().Be(0);
    }

    // CR 613.7: what comes last in layer 4 decides, and flying in layer 6 follows it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheLastTypeEffectDecidesWhetherACreatureFlies(bool artifact)
    {
        using var game = Seats(2);
        var effects = game.Services.Effects;
        game.Place(game.Alice, Giants);
        var first = Put(game, game.Alice);
        var second = Put(game, game.Alice);
        ContinuousEffect Give(Permanent creature) => artifact
            ? TypeEffects.AddType(creature, CardType.Artifact) : TypeEffects.AddSupertype(creature, CardSupertype.Legendary);
        ContinuousEffect Take(Permanent creature) => artifact
            ? new DefinedEffect(ContinuousEffectDef.Of(Selector.Source, new LayerPart.Type(TypeChange.Remove(types: [CardType.Artifact]))),
                Layer.Type, creature)
            : TypeEffects.RemoveSupertype(creature, CardSupertype.Legendary);

        effects.Register(Take(first));
        effects.Register(Give(first));
        effects.Register(Give(second));
        effects.Register(Take(second));

        first.HasEffectiveKeyword("Flying").Should().BeTrue();
        second.HasEffectiveKeyword("Flying").Should().BeFalse();
    }

    private static TestGame Seats(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        return seats == 4 ? new TestGame(seat, seat, seat, dave: seat) : new TestGame(seat, seat);
    }

    private static Permanent Put(TestGame game, Player player) =>
        (Permanent)game.Place(player, "Grizzly Bears");
}
