using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "plays fixed copy cases through the shared activation fixture")]
public sealed partial class ActivatedNextCastCopyInAGameTests
{
    internal const string Post = "Adaptive Training Post";
    private const string Family = "line." + SimpleActivationFamily.FamilyName;
    private const string Row = SimpleInstructionRows.NextCastCopy;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public async Task PaysThreeImmediatelyAndOnlyCopiesTheNextCastAfterResolution(int seats)
    {
        using var game = Table(seats);
        var post = (Permanent)await ScenarioKit.Cast(game, game.Alice, Post, "2U");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, post.Zone);
        var copies = game.Record<SpellCopiedEvent>();
        for (var count = 1; count <= 2; count++)
        {
            await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
            await game.ResolveAsync();
            Assert.Equal(count, Charges(post));
        }
        Assert.False(await Activate(game, post));
        Assert.Equal(2, Charges(post));

        // Two triggers both see two counters on casting. Only the first can add the third (CR 603.4).
        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await game.ResolveAsync();
        Assert.Equal(3, Charges(post));

        // At three the cast doesn't trigger, even though payment in response later lowers the count (CR 602.2b).
        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        Assert.True(await Activate(game, post));
        Assert.Equal(0, Charges(post));
        Assert.False(post.IsTapped);

        // This cast is above the activation; it can add a counter but cannot use a registration yet (CR 603.7).
        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await ResolveTop(game);
        Assert.Equal(1, Charges(post));
        await ResolveTop(game);
        Assert.Empty(copies);
        await ScenarioKit.Cast(game, game.Bob, "Disenchant", "1W", post);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, post.Zone);
        Assert.Empty(copies);

        var shock = await CannotBeCounteredGames.Cast(game, game.Alice,
            game.Place(game.Alice, "Shock", ZoneType.Hand), "R", game.Bob);
        await CounterAbilityGame.PutPending(game, game.Alice);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", shock);
        game.Script(game.Alice).QueueTargets([game.Alice]);
        await game.ResolveAsync();
        Assert.Same(game.Alice, Assert.Single(copies).Spell.Controller);
        Assert.Equal(18, game.Alice.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await game.ResolveAsync();
        Assert.Single(copies);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACounteredActivationKeepsThePaymentAndAnUnusedRegistrationExpires(bool counter)
    {
        using var game = Table(4);
        var post = Install(game, 3);
        var copies = game.Record<SpellCopiedEvent>();
        Assert.True(await Activate(game, post));
        if (counter)
        {
            await ScenarioKit.Cast(game, game.Bob, "Disallow", "1UU",
                Assert.Single(game.Services.Stack.TargetableOnStack()));
        }
        await game.ResolveAsync();
        Assert.Equal(0, Charges(post));
        if (!counter)
        {
            await game.RunTurnAsync(game.Alice);
            game.SetTurn(game.Alice, turn: 2);
        }
        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await game.ResolveAsync();
        Assert.Empty(copies);
        Assert.Equal(1, Charges(post));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public async Task EachActivationRegistersOnceAndOnlyRealActivationsPay(bool copy)
    {
        using var game = Table(4);
        var post = Install(game, 6);
        var copies = game.Record<SpellCopiedEvent>();
        Assert.True(await Activate(game, post));
        if (copy)
        {
            using var scope = game.Game.EnterScope();
            OntoTheStack.CopyActivation(game.Services.Stack,
                Assert.IsType<StackActivation>(game.Services.Stack.Top), game.Alice, game.Services.EventBus);
        }
        else Assert.True(await Activate(game, post));
        Assert.Equal(copy ? 3 : 0, Charges(post));

        using (game.Game.EnterScope())
            game.Services.Effects.Register(ControlEffects.Gain(post, game.Bob));
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Bob, "Dark Ritual", "B");
        await game.ResolveAsync();
        Assert.Empty(copies);

        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await game.ResolveAsync();
        Assert.Equal(2, copies.Count);
        Assert.All(copies, entry => Assert.Same(game.Alice, entry.Spell.Controller));
    }

    [Fact]
    public async Task TwentyPaidActivationsSurviveABlinkAndAreUsedExactlyOnce()
    {
        using var game = Table(4);
        var post = Install(game, 60);
        var copies = game.Record<SpellCopiedEvent>();
        for (var i = 0; i < 20; i++) Assert.True(await Activate(game, post));
        Assert.Equal(0, Charges(post));
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(post, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(post, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await game.ResolveAsync();
        Assert.Equal(20, copies.Count);
        Assert.Equal(1, Charges(post));
        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await game.ResolveAsync();
        Assert.Equal(20, copies.Count);
    }

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        game.SetTurn(game.Alice);
        return game;
    }

    private static int Charges(Permanent post) => post.Counters.Count(CounterType.Charge);

    private static Permanent Install(TestGame game, int counters)
    {
        var post = (Permanent)game.Place(game.Alice, Post);
        post.Counters.Add(CounterType.Charge, counters);
        return post;
    }

    private static Task<bool> Activate(TestGame game, Permanent post) =>
        game.ActivateAsync(game.Alice, Assert.Single(post.Abilities.OfType<ActivatedAbility>()));

    private static async Task ResolveTop(TestGame game)
    {
        await CounterAbilityGame.PutPending(game, game.Alice);
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
    }
}
