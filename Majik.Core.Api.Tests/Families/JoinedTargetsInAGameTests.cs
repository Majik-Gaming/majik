using Majik.Core.Abilities;
using Majik.Core.StateMachine;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Majik.Core.Api.Tests.WholeCards.OwnCardRows("two requests are legal and resolve independently in real games")]
public sealed class JoinedTargetsInAGameTests
{
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task BadlandsRevivalCanNameOneCardTwiceOrChooseNothing(int seats, bool sameCard)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var dead = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        var spell = Place(game, you, "Badlands Revival");
        game.AddMana(you, "GGGBB");
        for (var slot = 0; slot < 2; slot++) game.Script(you).QueueTargets(sameCard ? [dead] : []);
        Assert.True(await game.CastAsync(you, spell));
        Assert.All(game.Script(you).TargetRequestsSeen, req => Assert.Contains(dead, req.LegalCandidates));
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();
        Assert.Equal(sameCard ? ZoneType.Battlefield : ZoneType.Graveyard, dead.Zone);
        Assert.Equal(sameCard ? 1 : 0, moves.Count(move => move.Card == dead));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 1)]
    [InlineData(2, 2)]
    [InlineData(4, 3)]
    public async Task LeechingBiteKeepsEachLegalTarget(int seats, int gone)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var first = (Permanent)game.Place(you, "Hill Giant");
        var second = (Permanent)game.Place(game.Players[^1], "Hill Giant");
        var spell = Place(game, you, "Leeching Bite");
        game.AddMana(you, "GG");
        game.Script(you).QueueTargets([first]);
        game.Script(you).QueueTargets([second]);
        Assert.True(await game.CastAsync(you, spell));
        Assert.Collection(game.Script(you).TargetRequestsSeen,
            request => Assert.Contains(first, request.LegalCandidates),
            request =>
            {
                Assert.Equal("another target creature", request.Description);
                Assert.DoesNotContain(first, request.LegalCandidates);
                Assert.Contains(second, request.LegalCandidates);
            });
        if ((gone & 1) != 0) ScenarioKit.Leave(game, first, ZoneType.Exile);
        if ((gone & 2) != 0) ScenarioKit.Leave(game, second, ZoneType.Exile);
        await game.ResolveAsync();
        if ((gone & 1) == 0) Assert.Equal(4, first.GetEffectivePower());
        if ((gone & 2) == 0) Assert.Equal(2, second.GetEffectivePower());
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task MacabreWaltzDiscardsFromTheUpdatedHand(int seats, bool chooseCreature)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var returned = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        var spare = game.Place(you, "Island", ZoneType.Hand);
        var spell = Place(game, you, "Macabre Waltz");
        game.AddMana(you, "BB");
        game.Script(you).QueueTargets(chooseCreature ? [returned] : []);
        game.Script(you).QueueFromHand(choices =>
        {
            Assert.Equal(chooseCreature, choices.Contains(returned));
            return chooseCreature ? returned : spare;
        });
        Assert.True(await game.CastAsync(you, spell));
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();
        Assert.Equal(chooseCreature ? [ZoneType.Hand, ZoneType.Graveyard] : Array.Empty<ZoneType>(),
            moves.Where(move => move.Card == returned).Select(move => move.ToZone));
        Assert.Equal(chooseCreature ? ZoneType.Hand : ZoneType.Graveyard, spare.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachBotChoosesAnAllyToPumpAndAnOpponentToShrink(bool client)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        IPlayerAgent bot = client ? BotSeat.Create(you, "Default", 448, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        var friendly = (Permanent)game.Place(you, "Hill Giant");
        var hostile = (Permanent)game.Place(game.Players[^1], "Hill Giant");
        var spell = Place(game, you, "Consume Strength");
        game.SetTurn(you, StepStateType.PreCombatMain);
        game.AddMana(you, "BGG");
        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync();
        Assert.Equal(5, friendly.GetEffectivePower());
        Assert.Equal(1, hostile.GetEffectivePower());
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task EssenceCaptureKeepsTheCounterOnItsOwnRequest(int seats, bool chooseCreature)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var friendly = (Permanent)game.Place(you, "Hill Giant");
        var foe = game.Players[^1];
        game.SetTurn(foe);
        var creature = await ScenarioKit.Cast(game, foe, "Grizzly Bears", "GG");
        var spell = Place(game, you, "Essence Capture");
        game.AddMana(you, "UU");
        game.Script(you).QueueTargets([Assert.Single(game.Services.Stack.GetAll())]);
        game.Script(you).QueueTargets(chooseCreature ? [friendly] : []);
        Assert.True(await game.CastAsync(you, spell));
        if (chooseCreature)
            game.Services.Stack.Remove(game.Services.Stack.GetAll().Last());
        await game.ResolveAsync();
        Assert.Equal(chooseCreature ? 1 : 0, friendly.Counters.Count(CounterType.PlusOnePlusOne));
        if (!chooseCreature) Assert.Equal(ZoneType.Graveyard, creature.Zone);
    }

    private static Card Place(TestGame game, Player player, string name, ZoneType zone = ZoneType.Hand)
    {
        var result = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
        return game.Place(player, DefinitionBuild.Build(result.Card.Definition, player), zone);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task AetherHelixReturnsTheSurvivingTarget(int seats, bool exileGraveyardCard)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var definition = Assert.IsType<CardDefinition>(
            DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName("Aether Helix")!).Card?.Definition);
        var you = game.Alice;
        var permanent = game.Place(game.Players[^1], "Hill Giant");
        var dead = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        var spell = game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);
        game.AddMana(you, "UUUUG");
        game.Script(you).QueueTargets([permanent]);
        game.Script(you).QueueTargets([dead]);
        Assert.True(await game.CastAsync(you, spell));
        Assert.Collection(game.Script(you).TargetRequestsSeen,
            request => Assert.Contains(permanent, request.LegalCandidates),
            request => Assert.Contains(dead, request.LegalCandidates));

        using (game.Game.EnterScope())
        {
            var lost = exileGraveyardCard ? dead : permanent;
            game.Services.Zones.MoveCard(lost, lost.Zone, ZoneType.Exile);
        }

        await game.ResolveAsync();
        Assert.Equal(exileGraveyardCard ? ZoneType.Hand : ZoneType.Exile, permanent.Zone);
        Assert.Equal(exileGraveyardCard ? ZoneType.Exile : ZoneType.Hand, dead.Zone);
    }
}
