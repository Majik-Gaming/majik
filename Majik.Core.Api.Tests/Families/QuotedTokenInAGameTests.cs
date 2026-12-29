using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class QuotedTokenInAGameTests
{
    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task AwakeningZoneMakesAnImmediatelyUsableManaSource(int seats, bool accept)
    {
        const string name = "Awakening Zone";
        using var game = Table(seats, name);
        game.Place(game.Alice, name);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueYesNo(accept);

        await game.BeginStepAsync(StepStateType.Upkeep);

        var tokens = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken);
        if (!accept)
        {
            Assert.Empty(tokens);
            return;
        }

        var spawn = Assert.Single(tokens);
        Assert.True(spawn.HasSummoningSickness);
        spawn.Tap();
        var mana = Assert.Single(spawn.EffectiveAbilities.OfType<ManaAbility>());
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(spawn, mana)));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("{C}")), game.Alice.ManaPool.Counts);
        Assert.False(spawn.IsPresentOnBattlefield);
        Assert.True(game.Services.Stack.IsEmpty);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Dread Drone", 2, 2)]
    [InlineData("Dread Drone", 2, 4)]
    [InlineData("Emrakul's Hatcher", 3, 2)]
    [InlineData("Emrakul's Hatcher", 3, 4)]
    [InlineData("Kozilek's Predator", 2, 2)]
    [InlineData("Kozilek's Predator", 2, 4)]
    [InlineData("Nest Invader", 1, 2)]
    [InlineData("Nest Invader", 1, 4)]
    public async Task AStolenTappedSpawnCanPayWhileItsNewControllerCasts(string name, int count, int seats)
    {
        using var game = Table(seats, name);
        game.Enter(game.Alice, name);
        await game.ResolveAsync();
        var spawns = Tokens(game).ToArray();
        Assert.Equal(count, spawns.Length);
        Assert.All(spawns, spawn =>
        {
            Assert.Equal("Eldrazi Spawn Token", spawn.Name);
            Assert.Equal((0, 1), spawn.PrintedPowerToughness);
            Assert.Empty(spawn.GetEffectiveColors());
            Assert.Single(spawn.Abilities.OfType<ManaAbility>());
        });
        var spawn = spawns[0];
        game.Services.Effects.Register(ControlEffects.Gain(spawn, game.Bob));
        game.SetTurn(game.Bob);
        spawn.Tap();
        game.AddMana(game.Bob, "G");
        var spell = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        game.Script(game.Bob).QueueMana(request => request.AnswerFrom([spawn]));

        Assert.True(await game.CastAsync(game.Bob, spell));
        await game.ResolveAsync();

        Assert.False(spawn.IsPresentOnBattlefield);
        Assert.All(spawns.Skip(1), other => Assert.True(other.IsPresentOnBattlefield));
        Assert.True(spell.IsPresentOnBattlefield);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.True(game.Bob.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EdgewallPacksRatAndItsCopyCannotBlock(int seats)
    {
        const string name = "Edgewall Pack";
        using var game = Table(seats, name);
        var pack = (Permanent)game.Enter(game.Alice, name);
        await game.ResolveAsync();
        Assert.True(pack.HasEffectiveKeyword("Menace"));
        var rat = Assert.Single(Tokens(game));
        var copy = await Copy(game, rat);
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");

        Assert.False(BlockLegality.CanBlock(rat, attacker, game.Services.Effects));
        Assert.False(BlockLegality.CanBlock(copy, attacker, game.Services.Effects));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BothPestsGiveLifeToTheirControllerWhenTheyDie(int seats)
    {
        const string name = "Professor of Zoomancy";
        using var game = Table(seats, name);
        var professor = (Permanent)game.Enter(game.Alice, name);
        await game.ResolveAsync();
        Assert.Equal((4, 3), professor.PrintedPowerToughness);
        var pest = Assert.Single(Tokens(game));
        game.Services.Effects.Register(AbilityEffects.Grant(pest, "Flying"));
        var copy = await Copy(game, pest);
        Assert.False(copy.HasEffectiveKeyword("Flying"));
        game.Leave(professor, ZoneType.Graveyard);
        game.Services.Effects.Register(ControlEffects.Gain(pest, game.Bob));
        var aliceLife = game.Alice.LifeTotal;
        var bobLife = game.Bob.LifeTotal;

        game.Leave(pest, ZoneType.Graveyard);
        game.Leave(copy, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(aliceLife, game.Alice.LifeTotal);
        Assert.Equal(bobLife + 2, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReefWormsThreeCreaturesDieInOrder(int seats)
    {
        const string name = "Reef Worm";
        using var game = Table(seats, name);
        var worm = game.Place(game.Alice, name);
        game.Leave(worm, ZoneType.Graveyard);
        await game.ResolveAsync();
        var fish = Assert.Single(Tokens(game));
        Assert.Equal("Fish Token", fish.Name);
        Assert.Equal((3, 3), fish.PrintedPowerToughness);
        game.Services.Effects.Register(ControlEffects.Gain(fish, game.Bob));
        game.Leave(fish, ZoneType.Graveyard);
        await game.ResolveAsync();
        var whale = Assert.Single(Tokens(game));
        Assert.Equal("Whale Token", whale.Name);
        Assert.Same(game.Bob, whale.Controller);
        Assert.Equal((6, 6), whale.PrintedPowerToughness);
        game.Leave(whale, ZoneType.Graveyard);
        await game.ResolveAsync();
        var kraken = Assert.Single(Tokens(game));
        Assert.Equal("Kraken Token", kraken.Name);
        Assert.Same(game.Bob, kraken.Controller);
        Assert.Equal((9, 9), kraken.PrintedPowerToughness);
    }

    [Theory]
    [InlineData("create a 1/1 black Rat creature token with \"This token can't block.")]
    [InlineData("create a 1/1 black Rat creature token with \"This token can't block.\" extra")]
    [InlineData("create a 1/1 black Rat creature token. They have \"This token can't block.\"")]
    [InlineData("create two 0/1 colorless Eldrazi Spawn creature tokens. It has \"Sacrifice this token: Add {C}.\"")]
    [InlineData("create a 0/1 colorless Eldrazi Spawn creature token with \"Sacrifice this land: Add {C}.\"")]
    public void APartialMismatchedOrUnrelatedQuoteIsRefused(string text) =>
        Assert.Null(Grammar.Engine.Start().Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, new Phrase(text)));

    private static IEnumerable<Permanent> Tokens(TestGame game) =>
        game.Players.SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>()).Where(card => card.IsToken);

    private static async Task<Permanent> Copy(TestGame game, Permanent source) =>
        Assert.Single(await TokenFactory.CreateCopiesAsync(source, game.Bob,
            ResolutionContext.For(game.Bob, game.Script(game.Bob), game.Context(game.Bob), chosenTargets: null)));

    private static TestGame Table(int seats, string name)
    {
        var result = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        return new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            definitions: new Dictionary<string, CardDefinition> { [name] = result.Card!.Definition });
    }
}
