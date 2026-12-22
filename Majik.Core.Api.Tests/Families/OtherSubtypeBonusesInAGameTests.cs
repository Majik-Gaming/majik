using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class OtherSubtypeBonusesInAGameTests
{
    private const string Regal = "Regal Imperiosaur";
    private const string Changeling = "Universal Automaton";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheGeneratedCreatureCastsInAPlayersCommanderGame(int seats)
    {
        const string commander = "Ghalta, Primal Hunger";
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Regal], repository, seats).Should().BeEmpty();
        DeckCheck.Problems([new(commander, 1, IsCommander: true), new(Regal, 1), new("Forest", 98)],
            [], GameFormat.Commander, repository, seats).Should().BeEmpty();

        var seat = new TestSeat(Deck: ["Forest"], Commanders: [commander]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, format: GameFormat.Commander, playersGame: true);
        var caster = game.Players[^1];
        game.SetTurn(caster);
        var changeling = (Permanent)game.Place(caster, Changeling);
        var bear = (Permanent)game.Place(caster, "Grizzly Bears");
        var foes = game.Players.Where(player => player != caster)
            .Select(player => (Permanent)game.Place(player, Changeling)).ToArray();

        var source = (Permanent)await ScenarioKit.Cast(game, caster, Regal, "{1}{G}{G}");
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Battlefield);
        StaticBonusProof.Stats(source).Should().Be((5, 4));
        StaticBonusProof.Stats(changeling).Should().Be((2, 2));
        StaticBonusProof.Stats(bear).Should().Be((2, 2));
        foreach (var foe in foes) StaticBonusProof.Stats(foe).Should().Be((1, 1));
    }

    [Fact]
    [ProvesFamily(StaticBonusProofTests.F, Scenario.LastKnownInformation, Partition = StaticBonusFamily.GroupPtOther)]
    public void TwoSourcesBoostEachOtherOnceAndTheirSnapshotRetainsTheBonus()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Regal);
        var ally = (Permanent)game.Place(game.Alice, Changeling);
        var opponent = (Permanent)game.Place(game.Bob, Changeling);
        StaticBonusProof.Stats(source).Should().Be((5, 4));
        StaticBonusProof.Stats(ally).Should().Be((2, 2));

        var copy = TokenFactory.CreateCopies(source, game.Alice, zones: game.Services.Zones).Single();
        copy.Ref.Should().NotBe(source.Ref);
        StaticBonusProof.Stats(source).Should().Be((6, 5));
        StaticBonusProof.Stats(copy).Should().Be((6, 5));
        StaticBonusProof.Stats(ally).Should().Be((3, 3));

        var change = ControlEffects.Gain(copy, game.Bob);
        game.Services.Effects.Register(change);
        StaticBonusProof.Stats(source).Should().Be((5, 4));
        StaticBonusProof.Stats(copy).Should().Be((5, 4));
        StaticBonusProof.Stats(ally).Should().Be((2, 2));
        StaticBonusProof.Stats(opponent).Should().Be((2, 2));
        game.Services.Effects.Unregister(change);
        StaticBonusProof.Stats(opponent).Should().Be((1, 1));

        var fork = SandboxGame.From(game.Players, new GameRandom(16), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var forkSource = (Permanent)fork.State.CopyOf(source);
        var forkCopy = (Permanent)fork.State.CopyOf(copy);
        using (fork.Driver.Open())
        {
            StaticBonusProof.Stats(forkSource).Should().Be((6, 5));
            StaticBonusProof.Stats(forkCopy).Should().Be((6, 5));
            fork.Game.Services.Zones.MoveCard(forkCopy, ZoneType.Battlefield, ZoneType.Exile);
            StaticBonusProof.Stats(forkSource).Should().Be((5, 4));
        }
        StaticBonusProof.Stats(source).Should().Be((6, 5));

        var moves = game.Record<CardMovedEvent>();
        ScenarioKit.Leave(game, copy);
        var departed = moves.Single(move => move.Card == copy).Departed!;
        (departed.Power, departed.Toughness).Should().Be((6, 5));
        StaticBonusProof.Stats(source).Should().Be((5, 4));
        StaticBonusProof.Stats(ally).Should().Be((2, 2));
        ScenarioKit.Leave(game, source);
        StaticBonusProof.Stats(ally).Should().Be((1, 1));
    }

    [Fact]
    public void TheBonusUsesCurrentSubtypeAndControl()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Regal);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var changeling = (Permanent)game.Place(game.Alice, Changeling);
        var effects = game.Services.Effects;
        StaticBonusProof.Stats(bear).Should().Be((2, 2));
        StaticBonusProof.Stats(changeling).Should().Be((2, 2));

        var dinosaur = TypeEffects.AddSubtype(bear, CardSubtype.Dinosaur);
        effects.Register(dinosaur);
        StaticBonusProof.Stats(bear).Should().Be((3, 3));
        var loss = TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(changeling);
        effects.Register(loss);
        StaticBonusProof.Stats(changeling).Should().Be((1, 1));
        effects.Unregister(loss);
        StaticBonusProof.Stats(changeling).Should().Be((2, 2));

        effects.Register(ControlEffects.Gain(bear, game.Bob));
        StaticBonusProof.Stats(bear).Should().Be((2, 2));
        effects.Unregister(dinosaur);
        StaticBonusProof.Stats(bear).Should().Be((2, 2));
    }

    // CR 611.3a, 613.4c: every creature you control, also an animated land; two sources add up.
    [Theory]
    [InlineData("Glorious Anthem", 1, 1)]
    [InlineData("Fire Nation's Conquest", 1, 0)]
    public void TheAnthemBoostsEveryCreatureYouControlOnly(string name, int power, int toughness)
    {
        using var game = new TestGame(carol: new());
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var third = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var land = (Permanent)game.Place(game.Alice, "Forest");
        game.Services.Effects.Register(TypeEffects.AddType(land, CardType.Creature));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(land, 3, 3));

        var source = (Permanent)game.Place(game.Alice, name);
        var second = (Permanent)game.Place(game.Alice, name);

        (mine.GetEffectivePower(), mine.GetEffectiveToughness()).Should().Be((2 + 2 * power, 2 + 2 * toughness));
        (land.GetEffectivePower(), land.GetEffectiveToughness()).Should().Be((3 + 2 * power, 3 + 2 * toughness));
        foreach (var creature in new[] { theirs, third })
            (creature.GetEffectivePower(), creature.GetEffectiveToughness()).Should().Be((2, 2));

        ScenarioKit.Leave(game, second);
        (mine.GetEffectivePower(), mine.GetEffectiveToughness()).Should().Be((2 + power, 2 + toughness));
        ScenarioKit.Leave(game, source);
        (mine.GetEffectivePower(), mine.GetEffectiveToughness()).Should().Be((2, 2));
    }

    // CR 109.5, 611.3a: the anthem follows its controller and its ability. CR 613.4b–c: it adds to a base set later.
    [Fact]
    public void TheAnthemFollowsItsControllerItsAbilityAndALaterBase()
    {
        using var game = new TestGame(carol: new());
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var third = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var source = (Permanent)game.Place(game.Alice, "Dictate of Heliod");
        var effects = game.Services.Effects;
        StaticBonusProof.Stats(mine).Should().Be((4, 4));

        var stolen = ControlEffects.Gain(theirs, game.Alice);
        effects.Register(stolen);
        StaticBonusProof.Stats(theirs).Should().Be((4, 4), "it is a creature Alice controls now");
        effects.Unregister(stolen);
        StaticBonusProof.Stats(theirs).Should().Be((2, 2));

        var given = ControlEffects.Gain(source, game.Carol);
        effects.Register(given);
        StaticBonusProof.Stats(mine).Should().Be((2, 2));
        StaticBonusProof.Stats(theirs).Should().Be((2, 2));
        StaticBonusProof.Stats(third).Should().Be((4, 4));
        effects.Unregister(given);

        effects.Register(PtEffects.BecomesPtUntilEndOfTurn(mine, 0, 1));
        StaticBonusProof.Stats(mine).Should().Be((2, 3));

        effects.Register(AbilityEffects.LoseAll(source));
        StaticBonusProof.Stats(mine).Should().Be((0, 1), "the source has no ability");
    }
}
