using Majik.Bot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class NamedCreatureTokensInAGameTests
{
    private const string Ragavan = "First Mate Ragavan";
    private const string Creation = "create First Mate Ragavan, a legendary 2/1 red Monkey Pirate creature token";
    private const string Fallback = Creation + ". It gains haste until end of turn";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheFallbackMakesANamedLegendAndACopyLosesTheTemporaryHaste(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        await Make(game, game.Alice);
        var original = Assert.Single(Tokens(game.Alice));
        Assert.True(original.HasEffectiveKeyword("Haste"));

        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Rite of Replication", "2UU", original);
        await game.ResolveAsync();

        var copy = Assert.Single(Tokens(game.Bob));
        Assert.False(copy.HasEffectiveKeyword("Haste"));
        foreach (var token in new[] { original, copy })
        {
            Assert.Equal(Ragavan, token.Name);
            Assert.Contains(CardSupertype.Legendary, token.GetEffectiveSupertypes());
            Assert.Equal(new[] { CardSubtype.Monkey, CardSubtype.Pirate }, token.GetEffectiveSubtypes().Order());
            Assert.Equal(new[] { ManaColor.Red }, token.GetEffectiveColors());
            Assert.Equal((2, 1), (token.GetEffectivePower(), token.GetEffectiveToughness()));
        }
    }

    [Fact]
    public async Task BothDoubledEntrantsHaveHasteWhenTheControllerChoosesWhichLegendToKeep()
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Bob);
        await Make(game, game.Bob, Creation);
        var opposingLegend = Assert.Single(Tokens(game.Bob));
        game.SetTurn(game.Alice);
        await ScenarioKit.PutReplacement(game, game.Alice, "Parallel Lives");
        Assert.True(await game.CastAsync(game.Alice, PutSpell(game, game.Alice, Fallback)));

        Permanent? forkChoice = null;
        var fork = SandboxGame.From(game.Game.Players, new GameRandom(1), _ =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueChoice(options =>
            {
                forkChoice = (Permanent)Assert.Single(Keep(options, 1));
                return [forkChoice];
            });
            return script;
        }, game.Services.Stack, game.Services.TurnState);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        var forkWinner = Assert.Single(Tokens(fork.Game.Players[0]));
        Assert.Same(forkChoice, forkWinner);
        Assert.True(forkWinner.HasEffectiveKeyword("Haste"));
        var nested = SandboxGame.From(fork.Game.Players, new GameRandom(2), _ => new ScriptedAgent(),
            fork.Game.Services.Stack, fork.Game.Services.TurnState);
        Assert.True(nested.State.IsComplete);
        var nestedWinner = Assert.Single(Tokens(nested.Game.Players[0]));
        Assert.Equal(forkWinner.Ref, nestedWinner.Ref);
        Assert.Equal(Ragavan, nestedWinner.Name);
        Assert.True(nestedWinner.HasEffectiveKeyword("Haste"));
        Assert.Empty(Tokens(game.Alice));

        Permanent? liveWinner = null;
        game.Script(game.Alice).QueueChoice(options =>
        {
            liveWinner = (Permanent)Assert.Single(Keep(options, 0));
            return [liveWinner];
        });
        var moved = game.Record<CardMovedEvent>();
        await game.ResolveAsync();

        Assert.Same(liveWinner, Assert.Single(Tokens(game.Alice)));
        Assert.NotEqual(forkWinner.InstanceId, liveWinner!.InstanceId);
        Assert.Same(opposingLegend, Assert.Single(Tokens(game.Bob)));
        Assert.False(opposingLegend.HasEffectiveKeyword("Haste"));
        Assert.Equal(2, moved.Count(move => move.ToZone == ZoneType.Battlefield && move.Card.Name == Ragavan));
        Assert.Single(moved, move => move.ToZone == ZoneType.Graveyard && move.Card.Name == Ragavan);

        static IReadOnlyList<object> Keep(IReadOnlyList<object> offered, int index)
        {
            Assert.Equal(2, offered.Count);
            Assert.All(offered, option =>
            {
                var token = Assert.IsAssignableFrom<Permanent>(option);
                Assert.Equal(Ragavan, token.Name);
                Assert.True(token.HasEffectiveKeyword("Haste"));
            });
            return [offered[index]];
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    public async Task TheGrantFollowsOnlyTheCreationReplacementBatch(int count)
    {
        using var game = new TestGame();
        await Make(game, game.Alice, "create a 1/1 white Bird creature token");
        var earlierBird = Assert.Single(Tokens(game.Alice));
        var replacement = new TokenFactory.TokenSpec(1, 1, [CardSubtype.Bird], Colors: [ManaColor.White]);
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => intent.Spec.Named == Ragavan,
            (intent, _) => intent with { Count = count, Spec = replacement, Controller = game.Bob }));

        await Make(game, game.Alice);

        Assert.Same(earlierBird, Assert.Single(Tokens(game.Alice)));
        Assert.False(earlierBird.HasEffectiveKeyword("Haste"));
        var created = Tokens(game.Bob).ToArray();
        Assert.Equal(count, created.Length);
        Assert.All(created, token =>
        {
            Assert.Equal(earlierBird.Name, token.Name);
            Assert.True(token.HasEffectiveKeyword("Haste"));
        });
    }

    [Fact]
    public async Task ATokenContributedByAnEntryReplacementDoesNotReceiveHaste()
    {
        using var game = new TestGame();
        var bird = new TokenFactory.TokenSpec(1, 1, [CardSubtype.Bird]);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => intent.ToZone == ZoneType.Battlefield && intent.Card.Name == Ragavan,
            (_, _) => throw new InvalidOperationException("Expected an awaited entry."),
            async (_, _, context) =>
            {
                await TokenFactory.CreateOnBattlefieldAsync(bird, game.Bob, context);
                return null;
            }));

        await Make(game, game.Alice);

        Assert.Empty(Tokens(game.Alice));
        var bystander = Assert.Single(Tokens(game.Bob));
        Assert.Equal("Bird Token", bystander.Name);
        Assert.False(bystander.HasEffectiveKeyword("Haste"));
    }

    [Fact]
    public async Task ControlChangeKeepsHasteUntilCleanupAndBlinkEndsTheToken()
    {
        using var game = new TestGame();
        await Make(game, game.Alice);
        var original = Assert.Single(Tokens(game.Alice));
        game.Services.Effects.Register(ControlEffects.Gain(original, game.Bob));
        await game.ResolveAsync();
        Assert.Same(original, Assert.Single(Tokens(game.Bob)));
        Assert.True(original.HasEffectiveKeyword("Haste"));
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        Assert.Same(original, Assert.Single(Tokens(game.Bob)));
        Assert.False(original.HasEffectiveKeyword("Haste"));

        game.SetTurn(game.Alice, turn: 2);
        await Make(game, game.Alice);
        var newToken = Assert.Single(Tokens(game.Alice));
        Assert.True(newToken.HasEffectiveKeyword("Haste"));
        await ScenarioKit.Cast(game, game.Alice, "Flicker of Fate", "1W", newToken);
        await game.ResolveAsync();
        Assert.Empty(Tokens(game.Alice));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsKeepALegendAndAttackWithItThatTurn(bool client)
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Alice, "Parallel Lives");
        game.Bob.LoseLife(18);
        game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());

        await Make(game, game.Alice);

        var survivor = Assert.Single(Tokens(game.Alice));
        Assert.True(survivor.HasEffectiveKeyword("Haste"));
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        Assert.Equal(0, game.Bob.LifeTotal);
    }

    private static EffectDef.CreateCreatureTokens Read(string words) => Assert.IsType<EffectDef.CreateCreatureTokens>(
        Grammar.Engine.Start().Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, new Phrase(words)));

    private static Card PutSpell(TestGame game, Player player, string words)
    {
        return game.Place(player, (Card)DefinitionBuild.Build(Definition(words), player), ZoneType.Hand);
    }

    private static CardDefinition Definition(string words) =>
        CardDefinition.Sorcery("Token Witness", "{0}").Spell(static _ => { }, Read(words)).Build();

    private static async Task Make(TestGame game, Player player, string words = Fallback)
    {
        Assert.True(await game.CastAsync(player, PutSpell(game, player, words)));
        await game.ResolveAsync();
    }

    private static IEnumerable<Permanent> Tokens(Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken);

    [Theory]
    [InlineData(Fallback, Ragavan, CreatedTokenHasteReference.It)]
    [InlineData("create a 1/1 red Goblin creature token. That token gains haste until end of turn", null, CreatedTokenHasteReference.ThatToken)]
    [InlineData("create Voja, Friend to Elves, a legendary 3/3 green and white Wolf creature token", "Voja, Friend to Elves", null)]
    [InlineData("create Venser's Sentinel, a legendary 8/8 colorless Golem artifact creature token with flying", "Venser's Sentinel", null)]
    public void CreationAndGrantRoundTrip(string words, string? name, CreatedTokenHasteReference? haste)
    {
        var tokens = Read(words);
        Assert.Equal(name, tokens.Named);
        Assert.Equal(name is not null, tokens.Legendary);
        Assert.Equal(haste is { } reference ? new CreatedTokenHaste(reference, UntilEndOfTurn: true) : null, tokens.GrantedHaste);
        Assert.DoesNotContain("Haste", tokens.Keywords);
        Assert.Equal(words, Grammar.Engine.Start().Render(NodeKind.Effect, tokens));
        var source = Assert.IsType<string>(tokens.SourceIn(new DefinitionSourceWriter("Token Witness")));
        if (name is not null)
        {
            Assert.Contains($"Named = \"{name}\"", source, StringComparison.Ordinal);
            Assert.Contains("Legendary = true", source, StringComparison.Ordinal);
        }
        if (haste is not null)
            Assert.Contains($"GrantedHaste = new CreatedTokenHaste(CreatedTokenHasteReference.{haste}, true)", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Creation + ". It gains haste until end of turn and attacks if able")]
    [InlineData(Creation + ". It gains haste until your next turn")]
    [InlineData(Creation + ". Those tokens gain haste until end of turn")]
    [InlineData("create First Mate Ragavan, a 2/1 red Monkey Pirate creature token")]
    [InlineData("create First Mate Ragavan, a legendary 2/1 red Monkey Pirate creature tokens")]
    public void APartialOrDifferentInstructionIsUnread(string words) =>
        Assert.Null(Grammar.Engine.Start().Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, new Phrase(words)));
}
