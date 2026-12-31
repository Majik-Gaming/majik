using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SharedInstructionInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily("line.simple-activation", Scenario.Replacement, Partition = "predefined-tokens")]
    public async Task AnInvestigationDoubledIntoTwoCluesStillHappensOnce(int seats)
    {
        const string name = "Floodhound";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        await game.EnterAsync(game.Alice, "Parallel Lives");
        var hound = (Permanent)game.Place(game.Alice, name);
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "3");
        var actions = game.Record<KeywordActionEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(hound.Abilities.OfType<ActivatedAbility>())));
        using (game.Game.EnterScope()) hound.ChangeController(game.Bob);
        await game.ResolveAsync();

        var investigation = Assert.Single(actions, action => action.Action == KeywordActionFamilies.Investigate);
        Assert.Same(game.Alice, investigation.Player);
        var clues = game.Alice.Zones.Battlefield.CardsView.Where(card => card.Name == "Clue Token").ToArray();
        Assert.Equal(2, clues.Length);
        Assert.Equal(clues, investigation.Objects);
        Assert.All(clues, clue => Assert.Same(game.Alice, clue.Owner));
        Assert.All(game.Players.Skip(1), seat =>
            Assert.DoesNotContain(seat.Zones.Battlefield.CardsView, card => card.Name == "Clue Token"));

        var top = game.Place(game.Alice, "Forest", ZoneType.Library);
        var clue = (Permanent)clues[0];
        var draw = Assert.Single(clue.Abilities.OfType<ActivatedAbility>());
        game.AddMana(game.Alice, "1");
        Assert.False(await game.ActivateAsync(game.Alice, draw));
        Assert.Equal(ZoneType.Battlefield, clue.Zone);
        game.AddMana(game.Alice, "1");
        var fork = SandboxGame.From(game.Players, new GameRandom(16), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var forkedAlice = fork.State.PlayerFor(game.Alice);
        var forkedClue = (Permanent)fork.State.CardMap[clue.InstanceId];
        using (fork.Driver.Open())
        {
            var activation = Assert.Single(forkedClue.Abilities.OfType<ActivatedAbility>());
            Assert.True(await fork.Driver.ActAsync(forkedAlice, new PriorityAction.ActivateAbility(activation, [])));
            await fork.Driver.PriorityRoundAsync();
        }
        Assert.True(await game.ActivateAsync(game.Alice, draw));
        await game.ResolveAsync();

        Assert.Equal(top.Name, Assert.Single(forkedAlice.Zones.Hand.CardsView).Name);
        Assert.Same(top, Assert.Single(game.Alice.Zones.Hand.CardsView));
        Assert.Single(game.Alice.Zones.Battlefield.CardsView, card => card.Name == "Clue Token");
        Assert.Single(forkedAlice.Zones.Battlefield.CardsView, card => card.Name == "Clue Token");
        Assert.Single(actions, action => action.Action == KeywordActionFamilies.Investigate);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ASpellCanInvestigateAfterItsFirstInstruction(int seats, bool replaceClue)
    {
        const string name = "Press for Answers";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        var spell = game.Place(game.Alice, name, Majik.Core.Zones.ZoneType.Hand);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1U");
        var actions = game.Record<KeywordActionEvent>();
        if (replaceClue)
            game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
                (intent, _) => intent.Controller == game.Alice,
                (intent, _) => intent with { Spec = TokenFactory.PredefinedSpec(PredefinedToken.Food) }, oneShot: true));

        Assert.True(await game.CastAsync(game.Alice, spell, target));
        Assert.False(target.IsTapped);
        Assert.Empty(actions);

        await game.ResolveAsync();
        Assert.True(target.IsTapped);
        var investigation = Assert.Single(actions);
        Assert.Equal(KeywordActionFamilies.Investigate, investigation.Action);
        var created = Assert.Single(game.Alice.Zones.Battlefield.CardsView);
        Assert.Same(created, Assert.Single(investigation.Objects));
        Assert.Equal(replaceClue ? "Food Token" : "Clue Token", created.Name);
        Assert.Same(game.Alice, created.Owner);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task InvestigatingFromAnOptionalDeathTriggerAsksTheController(int seats, bool accept)
    {
        const string name = "Nick Valentine, Private Eye";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        var source = game.Place(game.Alice, name);
        var actions = game.Record<KeywordActionEvent>();
        game.Script(game.Alice).QueueYesNo(accept);
        game.Leave(source, Majik.Core.Zones.ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(accept ? 1 : 0, actions.Count(action => action.Action == KeywordActionFamilies.Investigate));
        Assert.Equal(accept ? 1 : 0, game.Alice.Zones.Battlefield.CardsView.Count(card => card.Name == "Clue Token"));
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, true, false)]
    [InlineData(4, false, true)]
    public async Task TheSameTreasureTapCostWaitsOnlyWhenTheSourceIsACreature(int seats, bool creature, bool animated)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var ability = Assert.Single(Generated("Glittermonger").Faces[0].Abilities.OfType<ActivatedAbilityDef>());
        var fixture = creature
            ? CardDefinition.Creature("Treasure fixture", "{2}", 2, 2)
            : CardDefinition.Artifact("Treasure fixture", "{2}");
        var source = (Permanent)await game.EnterAsync(game.Alice,
            DefinitionBuild.Build(fixture.WithAbility(ability).Build(), game.Alice));
        var tap = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var animation = animated ? TypeEffects.Animation(source, []) : null;
        if (animation is not null)
        {
            game.Services.Effects.Register(animation);
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(source, 2, 2));
            Assert.True(source.IsEffectivelyCreature());
        }

        Assert.Equal(!creature && !animated, await game.ActivateAsync(game.Alice, tap));
        if (creature)
        {
            game.Place(game.Alice, "Forest", Majik.Core.Zones.ZoneType.Library);
            await game.RunTurnAsync(game.Alice);
            game.SetTurn(game.Alice, turn: 2);
            Assert.True(await game.ActivateAsync(game.Alice, tap));
        }
        if (animation is not null)
        {
            game.Services.Effects.Unregister(animation);
            Assert.True(await game.ActivateAsync(game.Alice, tap));
        }

        await game.ResolveAsync();
        var treasure = Assert.Single(game.Alice.Zones.Battlefield.CardsView, card => card.Name == "Treasure Token");
        Assert.Same(game.Alice, treasure.Owner);
    }
}
