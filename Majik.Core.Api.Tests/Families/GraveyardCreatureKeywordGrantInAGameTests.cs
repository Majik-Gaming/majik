using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Definitions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(GraveyardCreatureKeywordGrantFamily.FamilyName)]
public sealed class GraveyardCreatureKeywordGrantInAGameTests
{
    private const string Anger = "Anger";
    private const string Bears = "Grizzly Bears";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    private static readonly GraveyardCreatureKeywordGrantFamily Family = new();

    public static bool Selects(CardEntity card) => NamedCardFactory.DefinitionOf(card.Name) is not null;

    public static IPlaysLine LineGame => new CardLineGame(async (name, lines) =>
    {
        foreach (var line in lines)
        {
            var grant = Assert.IsType<GraveyardCreatureKeywordGrantDef>(Assert.Single(Family.Define(line.Reading)!.Value));
            await PlayGrant(name, grant.LandType.ToString(), grant.KeywordName);
        }
    });

    private static async Task PlayGrant(string name, string land, string keyword)
    {
        using var game = Table.New(Variant.Plain, deck: ScenarioKit.Library);
        var owner = game.Players[^1];
        var creature = (Permanent)game.Place(owner, Bears);
        var enemy = (Permanent)game.Place(game.Alice, Bears);
        var source = (Permanent)game.Enter(owner, name);
        var basic = game.Enter(owner, land);
        Assert.True(source.HasEffectiveKeyword(keyword));
        Assert.False(creature.HasEffectiveKeyword(keyword));
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        game.Leave(source, ZoneType.Graveyard);
        Assert.True(creature.HasEffectiveKeyword(keyword));
        Assert.False(enemy.HasEffectiveKeyword(keyword));

        game.Leave(basic, ZoneType.Exile);
        Assert.False(creature.HasEffectiveKeyword(keyword));
        game.Enter(owner, land);
        Assert.True(creature.HasEffectiveKeyword(keyword));
        Move(game.Game, source, ZoneType.Exile);
        Assert.False(creature.HasEffectiveKeyword(keyword));
        Move(game.Game, source, ZoneType.Graveyard);
        Assert.True(creature.HasEffectiveKeyword(keyword));
        if (keyword != "Haste") await GrantedKeywordDoes.Does(game, creature, keyword.ToLowerInvariant(), name, currentTurn: false);
    }


    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheGraveyardCardAndControlledMountainEnableAttacksAndTapCosts(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var owner = game.Players[^1];
        game.SetTurn(owner);
        await game.EnterAsync(game.Alice, "Mountain");
        var theirs = (Permanent)await game.EnterAsync(game.Alice, Bears);
        var elf = (Permanent)await game.EnterAsync(owner, "Llanowar Elves");
        var anger = (Permanent)await ScenarioKit.Cast(game, owner, Anger, "3R");
        await game.ResolveAsync();

        AssertReady(anger, true);
        AssertReady(elf, false);
        var mana = new PriorityAction.ActivateManaAbility(elf, Assert.Single(elf.Abilities.OfType<ManaAbility>()));
        Assert.False(await game.ActAsync(owner, mana));

        var mountain = await game.EnterAsync(owner, "Mountain");
        AssertReady(elf, false);
        await ScenarioKit.Cast(game, game.Alice, "Shock", "R", anger);
        await game.ResolveAsync();
        Assert.Contains(anger, owner.Zones.Graveyard.GetCards());
        AssertReady(elf, true);
        AssertReady(theirs, false);
        Assert.True(await game.ActAsync(owner, mana));
        Assert.True(elf.IsTapped);
        elf.Untap();

        game.Leave(mountain, ZoneType.Graveyard);
        AssertReady(elf, false);
        Assert.False(await game.ActAsync(owner, mana));
        Assert.Empty(CardPlayability.RefusedIn([Anger], EmbeddedCardRepository.Shared, seats));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LosingFlyingAfterBlockersLeavesTheAttackerUnblocked(int seats)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains"]);
        using var game = new TestGame(seat, seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        var attacker = (Permanent)game.Place(game.Alice, Bears);
        var blocker = (Permanent)game.Place(game.Bob, Bears);
        var island = game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Wonder", ZoneType.Graveyard);
        attacker.ClearSummoningSickness();
        Assert.False(ColorEvasionProof.CheckOffer(game, game.Bob, attacker, blocker));
        game.Script(game.Alice).QueuePriorityAt(Majik.Core.StateMachine.StepStateType.DeclareBlockers, _ =>
        {
            Assert.True(attacker.HasEffectiveKeyword("Flying"));
            game.Leave(island, ZoneType.Exile);
            Assert.False(attacker.HasEffectiveKeyword("Flying"));
            return PriorityAction.Pass;
        });

        // CR 509.1h: the legality of an earlier declaration is settled.
        var combat = await KeywordLines.Fight(game, game.Alice, [attacker]);
        Assert.True(combat.Attacked(attacker));
        Assert.False(attacker.HasEffectiveKeyword("Flying"));
        Assert.False(combat.Blocked(blocker, attacker));
        Assert.Equal(2, combat.DealtBy(attacker, game.Bob));
    }

    [Fact]
    public async Task TheOwnerUsesEffectiveLandTypesAndControlAtTheTimeOfEachRead()
    {
        using var game = new TestGame();
        var owner = game.Alice;
        var theirMountain = (Permanent)await game.EnterAsync(game.Bob, "Mountain");
        var nonbasic = (Permanent)await game.EnterAsync(owner, "Wooded Foothills");
        var bear = (Permanent)await game.EnterAsync(owner, Bears);
        game.Place(owner, Anger, ZoneType.Graveyard);
        AssertReady(bear, false);

        var moon = await game.EnterAsync(game.Bob, "Blood Moon");
        Assert.Contains(CardSubtype.Mountain, nonbasic.GetEffectiveSubtypes());
        AssertReady(bear, true);
        Assert.True(LayerHaste(game.Game, bear));

        game.Leave(moon, ZoneType.Graveyard);
        AssertReady(bear, false);
        Assert.False(LayerHaste(game.Game, bear));
        var change = ControlEffects.Gain(theirMountain, owner);
        game.Services.Effects.Register(change);
        AssertReady(bear, true);
        game.Services.Effects.Unregister(change);
        AssertReady(bear, false);
    }

    [Fact]
    public async Task AStolenSourceUsesItsOwnerOnDeathAndRegistersEachGraveyardVisit()
    {
        using var game = new TestGame();
        var owner = game.Alice;
        await game.EnterAsync(owner, "Mountain");
        await game.EnterAsync(game.Bob, "Mountain");
        var ours = (Permanent)await game.EnterAsync(owner, Bears);
        var theirs = (Permanent)await game.EnterAsync(game.Bob, Bears);
        var anger = (Permanent)await game.EnterAsync(owner, Anger);
        game.Services.Effects.Register(ControlEffects.Gain(anger, game.Bob));
        Assert.Same(game.Bob, anger.Controller);
        AssertReady(ours, false);
        AssertReady(theirs, false);

        game.Leave(anger, ZoneType.Graveyard);
        Assert.Contains(anger, owner.Zones.Graveyard.GetCards());
        AssertReady(ours, true);
        AssertReady(theirs, false);
        Assert.True(LayerHaste(game.Game, ours));
        Assert.False(LayerHaste(game.Game, theirs));
        var first = Assert.Single(Grants(game.Game, anger));
        var firstTimestamp = first.Timestamp;

        Move(game.Game, anger, ZoneType.Exile);
        Assert.Empty(Grants(game.Game, anger));
        AssertReady(ours, false);
        Move(game.Game, anger, ZoneType.Graveyard);
        var second = Assert.Single(Grants(game.Game, anger));
        Assert.NotSame(first, second);
        Assert.True(second.Timestamp.CompareTo(firstTimestamp) > 0);
        AssertReady(ours, true);

        Move(game.Game, anger, ZoneType.Battlefield);
        Assert.Empty(Grants(game.Game, anger));
        AssertReady(ours, false);
        AssertReady(anger, true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATokenCopyKeepsItsOwnGraveyardGrantUntilItCeasesToExist(bool coverToken)
    {
        using var game = new TestGame();
        var owner = game.Alice;
        await game.EnterAsync(owner, "Mountain");
        var elf = (Permanent)await game.EnterAsync(owner, "Llanowar Elves");
        var anger = (Permanent)await game.EnterAsync(owner, Anger);
        var token = Assert.Single(TokenFactory.CreateCopies(anger, owner, zones: game.Services.Zones));
        if (coverToken)
        {
            var bear = (Permanent)await game.EnterAsync(owner, Bears);
            CopyEffects.RegisterCopy(game.Services.Effects, token, bear);
            Assert.False(token.HasEffectiveKeyword("Haste"));
        }

        var mana = Assert.Single(elf.Abilities.OfType<ManaAbility>());
        Assert.False(mana.CanActivate());
        game.Leave(token, ZoneType.Graveyard);
        Assert.Contains(token, owner.Zones.Graveyard.GetCards());
        Assert.Single(Grants(game.Game, token));
        Assert.True(LayerHaste(game.Game, elf));
        Assert.True(mana.CanActivate());

        game.CheckStateBasedActions();
        Assert.DoesNotContain(token, owner.Zones.Graveyard.GetCards());
        Assert.Empty(Grants(game.Game, token));
        Assert.False(LayerHaste(game.Game, elf));
        Assert.False(mana.CanActivate());
    }

    [Fact]
    public async Task IndependentGraveyardGrantsAreRemovedOnlyFromTheirOwnFork()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var owner = game.Players[^1];
        await game.EnterAsync(owner, "Mountain");
        var bearer = (Permanent)await game.EnterAsync(owner, Bears);
        var first = (Permanent)game.Place(owner, Anger, ZoneType.Graveyard);
        var second = (Permanent)game.Place(owner, Anger, ZoneType.Graveyard);
        var inLibrary = (Permanent)game.Place(owner, Anger, ZoneType.Library);
        AssertReady(bearer, true);

        var fork = Fork(game.Game);
        var copiedBearer = (Permanent)fork.State.CardMap[bearer.InstanceId];
        var copiedFirst = (Permanent)fork.State.CardMap[first.InstanceId];
        AssertReady(copiedBearer, true);
        Assert.Equal(Assert.Single(Grants(game.Game, first)).Timestamp, Assert.Single(Grants(fork.Game, copiedFirst)).Timestamp);
        Move(fork.Game, copiedFirst, ZoneType.Exile);
        Assert.Empty(Grants(fork.Game, copiedFirst));
        AssertReady(copiedBearer, true);

        var nested = Fork(fork.Game);
        var nestedBearer = (Permanent)nested.State.CardMap[bearer.InstanceId];
        var nestedSecond = (Permanent)nested.State.CardMap[second.InstanceId];
        Move(nested.Game, nestedSecond, ZoneType.Exile);
        Assert.Empty(Grants(nested.Game, nestedSecond));
        AssertReady(nestedBearer, false);
        Move(nested.Game, nestedSecond, ZoneType.Graveyard);
        Assert.Single(Grants(nested.Game, nestedSecond));
        AssertReady(nestedBearer, true);
        Move(nested.Game, nestedSecond, ZoneType.Exile);
        AssertReady(nestedBearer, false);

        var copiedLibraryCard = (Permanent)nested.State.CardMap[inLibrary.InstanceId];
        Move(nested.Game, copiedLibraryCard, ZoneType.Graveyard);
        Assert.Single(Grants(nested.Game, copiedLibraryCard));
        AssertReady(nestedBearer, true);
        Assert.Equal(ZoneType.Library, inLibrary.Zone);
        AssertReady(copiedBearer, true);
        AssertReady(bearer, true);
        Assert.Single(Grants(game.Game, first));
        Assert.Single(Grants(game.Game, second));
    }

    [Fact]
    public async Task AGraveyardGrantAtPrioritySurvivesSaveReplayAndAnotherFork()
    {
        static LiveTable Position()
        {
            var table = LiveTable.Create(
                new Seat(Hand: [Bears], Battlefield: ["Forest", "Forest", "Mountain"], Graveyard: [Anger]),
                new Seat(), new Seat(), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }

        var table = Position();
        using var game = table.Facade;
        var bear = (Permanent)table.In(table.Alice, ZoneType.Hand, Bears);
        GameSnapshot? saved = null;
        await table.RunAsync(prompt =>
        {
            if (bear.Zone == ZoneType.Battlefield && saved is null)
            {
                AssertReady(bear, true);
                saved = game.SaveSnapshot();
            }
            return prompt.LegalActions?.CastableCardIds.Contains(bear.InstanceId) == true ? LiveTable.Cast(bear) : null;
        });
        Assert.Empty(table.Problems);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Assert.IsType<GameSnapshot>(saved)))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var replayBear = (Permanent)replay.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == Bears);
        var replayAnger = (Permanent)replay.Alice.Zones.Graveyard.GetCards().Single(card => card.Name == Anger);
        AssertReady(replayBear, true);
        Assert.Single(Grants(replay.Game, replayAnger));
        var fork = Fork(replay.Game);
        Move(fork.Game, (Permanent)fork.State.CardMap[replayAnger.InstanceId], ZoneType.Exile);
        AssertReady((Permanent)fork.State.CardMap[replayBear.InstanceId], false);
        AssertReady(replayBear, true);
    }

    private static void AssertReady(Permanent creature, bool expected)
    {
        Assert.True(creature.HasSummoningSickness);
        Assert.Equal(expected, CombatAbilities.HasHaste(creature));
        Assert.Equal(expected, BlockLegality.CanAttack(creature, out _));
        Assert.Equal(expected, SummoningSicknessTapGate.CanTapForAbility(creature));
    }

    private static IEnumerable<DefinedStaticEffect> Grants(Game.Game game, Permanent source) =>
        game.Services.Effects.RegisteredEffects.OfType<DefinedStaticEffect>().Where(effect => ReferenceEquals(effect.Anchor, source));

    private static bool LayerHaste(Game.Game game, Permanent creature)
    {
        using var scope = game.EnterScope();
        return LegacyBoard.Capture(game).Compute()[creature.Ref].HasKeyword("Haste");
    }

    private static void Move(Game.Game game, Permanent card, ZoneType target)
    {
        using var scope = game.EnterScope();
        game.Services.Zones.MoveCard(card, card.Zone, target);
    }

    private static SandboxGame Fork(Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(349190919), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
}
