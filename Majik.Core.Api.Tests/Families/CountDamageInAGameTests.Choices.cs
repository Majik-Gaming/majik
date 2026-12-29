using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CountDamageInAGameTests
{
    /// <summary>CR 603.5: with only their own creatures to hit, both bots decline "you may", as they do for a printed number.</summary>
    [Theory]
    [InlineData("Murasa Pyromancer", false)]
    [InlineData("Murasa Pyromancer", true)]
    [InlineData("Munitions Expert", false)]
    [InlineData("Munitions Expert", true)]
    public async Task BothBotsDeclineToDamageTheirOwnCreature(string name, bool client)
    {
        using var game = NewGame(4);
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Ornithopter");
        game.SetAgent(game.Alice, DamageBot(game, client));
        var hits = game.Record<DamageDealtEvent>();

        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        Assert.Empty(hits);
    }

    /// <summary>CR 608.2c: the damage is one of two instructions, and its prompt still says what is counted.</summary>
    [Fact]
    public async Task APromptSaysTheCountWhenAnotherInstructionFollows()
    {
        using var game = NewGame(4);
        game.Place(game.Alice, "Vampire Nighthawk");
        var spell = game.Place(game.Alice, "Stensia Banquet", ZoneType.Hand);
        game.AddMana(game.Alice, "{2}{R}");

        Assert.True(await game.CastAsync(game.Alice, spell, game.Bob));

        Assert.Contains("equal to the number of Vampires you control",
            Assert.Single(game.Script(game.Alice).TargetRequestsSeen).Description);
        await game.ResolveAsync();
        Assert.Equal(19, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task TheClientBotKillsAPlaneswalkerWithTheFirstOfTwoInstructions()
    {
        using var game = NewGame(4);
        var spell = game.Place(game.Alice, "Stensia Banquet", ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Vampire Nighthawk");
        for (var i = 0; i < 30; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        var walker = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Chandra Nalaar"));
        walker.Counters.Remove(CounterType.Loyalty, walker.Counters.Count(CounterType.Loyalty) - 2);
        var bot = DamageBot(game, client: true);
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{2}{R}");

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(spell, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, walker.Zone);
    }

    /// <summary>CR 616.1, 800.4a: the only target leaves while it orders two replacements. No damage is dealt, and the
    /// life of a drain is still gained, for the target was legal as the spell began to resolve (CR 608.2b).</summary>
    [Fact]
    public async Task ADrainStillGainsWhenItsTargetConcedesDuringTheReplacementQuestion()
    {
        using var game = NewGame(4);
        game.Place(game.Alice, "Cleric of the Forward Order");
        game.Place(game.Alice, "Cleric of the Forward Order");
        game.Place(game.Alice, "Furnace of Rath");
        var bob = game.Bob;
        var leaver = new ConcedesAtTheReplacementQuestion(() =>
        {
            using var scope = game.Game.EnterScope();
            game.Game.Leave([bob], LeaveReason.Conceded);
        });
        game.SetAgent(bob, leaver);
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => ReferenceEquals(hit.TargetPlayer, bob), (hit, _) => hit with { Amount = hit.Amount - 1 }));
        var spell = game.Place(game.Alice, "Profane Prayers", ZoneType.Hand);
        var hits = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, "{2}{B}{B}");

        Assert.True(await game.CastAsync(game.Alice, spell, bob));
        await game.ResolveAsync();

        Assert.True(leaver.Asked);
        Assert.True(bob.HasLost);
        Assert.Empty(hits);
        Assert.Equal(22, game.Alice.LifeTotal);
    }

    private sealed class ConcedesAtTheReplacementQuestion(Action concede) : StubAgent, IPlayerAgent
    {
        internal bool Asked { get; private set; }

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<int> ChooseReplacementOrderAsync(GameContext ctx, IReadOnlyList<string> options, CancellationToken ct)
        {
            Asked = true;
            concede();
            return Task.FromResult(0);
        }
    }
}
