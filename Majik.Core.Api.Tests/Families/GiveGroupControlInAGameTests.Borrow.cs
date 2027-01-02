using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GiveGroupControlInAGameTests
{
    internal static Func<int, Task>? OrderedGame(string name, string words)
    {
        var games = new GiveGroupControlInAGameTests();
        if (words.Contains("each gain control of all creatures the other controls", StringComparison.Ordinal))
            return async seats =>
            {
                await games.TradingGroupsWorksWithBothSidesOrAnEmptySide(name, seats, bothSides: true);
                await games.TradingGroupsWorksWithBothSidesOrAnEmptySide(name, seats, bothSides: false);
            };
        if (words.StartsWith("Untap all creatures and gain control of them", StringComparison.Ordinal)
            || words.StartsWith("Gain control of all artifacts your opponents control until end of turn. Untap them.", StringComparison.Ordinal))
            return seats => games.PrintedOrderAndPronounsKeepExactlyTheSameGroup(name, seats);
        if (words.StartsWith("For each opponent, gain control of up to one target creature", StringComparison.Ordinal)
            && words.Contains("Untap those creatures. They gain haste", StringComparison.Ordinal))
            return seats => games.OnlyTheSurvivingPicksAreReadiedAndGainHaste(name, seats);
        return null;
    }

    [Fact]
    public async Task TheTradeCountsCreaturesAfterUntappingEndsAnEarlierGrant()
    {
        using var game = Table.New(atLeast: 4);
        var source = Put(game, game.Alice, "Grizzly Bears");
        var target = Put(game, game.Players[^1], "Craw Wurm");
        source.Tap();
        game.Services.Effects.Register(ControlEffects.GainWhile(target, game.Alice, source,
            new DurationDef.Conditional(Seq.Of(new DurationCondition(DurationObject.Source, DurationState.Tapped)))));
        Assert.Same(game.Alice, target.Controller);
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "2UU");
        var spell = game.Place(game.Alice, "Reins of Power", ZoneType.Hand);
        Assert.True(await game.CastAsync(game.Alice, spell, game.Bob));
        await game.ResolveAsync();
        Assert.Same(game.Bob, source.Controller);
        Assert.Same(game.Players[^1], target.Controller);
        Assert.False(target.HasEffectiveKeyword("Haste"));
    }

    [Theory]
    [InlineData("Reins of Power", 2, false)]
    [InlineData("Reins of Power", 4, true)]
    [InlineData("Twist Allegiance", 2, true)]
    [InlineData("Twist Allegiance", 4, false)]
    [Validates("Reins of Power", 1)]
    [Validates("Twist Allegiance", 1)]
    public async Task TradingGroupsWorksWithBothSidesOrAnEmptySide(string name, int seats, bool bothSides)
    {
        using var game = Table.New(atLeast: seats);
        var foe = game.Players[^1];
        var yours = bothSides ? Put(game, game.Alice, "Grizzly Bears") : null;
        var theirs = Put(game, foe, "Craw Wurm");
        var bystander = game.Players.Count > 2 ? Put(game, game.Bob, "Llanowar Elves") : null;
        var artifact = Put(game, foe, "Mind Stone");
        var red = name == "Twist Allegiance";
        yours?.Tap();
        theirs.Tap();
        artifact.Tap();
        var seesOtherController = new List<bool>();
        game.Services.EventBus.Subscribe<PermanentUntappedEvent>(entry =>
        {
            if (entry.Permanent == theirs) seesOtherController.Add(theirs.Controller == game.Alice);
        });
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargetChoice(request =>
        {
            Assert.Contains(foe, request.LegalCandidates);
            Assert.DoesNotContain(game.Alice, request.LegalCandidates);
            return [foe];
        });
        await Cast(game, name, red ? "6R" : "2UU");

        Assert.Equal(red, Assert.Single(seesOtherController));
        Assert.Same(game.Alice, theirs.Controller);
        Assert.False(theirs.IsTapped);
        Assert.True(theirs.HasEffectiveKeyword("Haste"));
        if (yours is not null)
        {
            Assert.Same(foe, yours.Controller);
            Assert.False(yours.IsTapped);
            Assert.True(yours.HasEffectiveKeyword("Haste"));
        }
        if (bystander is not null)
        {
            Assert.Same(game.Bob, bystander.Controller);
            Assert.False(bystander.HasEffectiveKeyword("Haste"));
        }
        Assert.Same(foe, artifact.Controller);
        Assert.True(artifact.IsTapped);

        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(foe, theirs.Controller);
        Assert.False(theirs.HasEffectiveKeyword("Haste"));
        if (yours is not null) Assert.Same(game.Alice, yours.Controller);
    }

    [Theory]
    [InlineData("Insurrection", 2)]
    [InlineData("Insurrection", 4)]
    [InlineData("Broadcast Takeover", 2)]
    [InlineData("Broadcast Takeover", 4)]
    [Validates("Insurrection", 1)]
    [Validates("Broadcast Takeover", 1)]
    public async Task PrintedOrderAndPronounsKeepExactlyTheSameGroup(string name, int seats)
    {
        using var game = Table.New(atLeast: seats);
        var beforeControl = name == "Insurrection";
        var foe = game.Players[^1];
        var target = Put(game, foe, beforeControl ? "Grizzly Bears" : "Mind Stone");
        var ready = Put(game, foe, beforeControl ? "Llanowar Elves" : "Ornithopter");
        var own = Put(game, game.Alice, beforeControl ? "Grizzly Bears" : "Ornithopter");
        var outside = Put(game, foe, beforeControl ? "Mind Stone" : "Grizzly Bears");
        target.Tap();
        own.Tap();
        outside.Tap();
        var untaps = new List<bool>();
        game.Services.EventBus.Subscribe<PermanentUntappedEvent>(entry =>
        {
            if (entry.Permanent == target) untaps.Add(target.Controller == game.Alice);
        });
        game.SetTurn(game.Alice);
        await Cast(game, name, beforeControl ? "5RRR" : "2RRR");

        Assert.Equal(!beforeControl, Assert.Single(untaps));
        Assert.Same(game.Alice, target.Controller);
        Assert.Same(game.Alice, ready.Controller);
        Assert.False(target.IsTapped);
        Assert.True(target.HasEffectiveKeyword("Haste"));
        Assert.True(ready.HasEffectiveKeyword("Haste"));
        Assert.Equal(!beforeControl, own.IsTapped);
        Assert.Equal(beforeControl, own.HasEffectiveKeyword("Haste"));
        Assert.True(outside.IsTapped);
        Assert.Same(foe, outside.Controller);
        Assert.False(outside.HasEffectiveKeyword("Haste"));
        var late = Put(game, foe, beforeControl ? "Grizzly Bears" : "Mind Stone");
        Assert.False(late.HasEffectiveKeyword("Haste"));
        Assert.Same(foe, late.Controller);

        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(foe, target.Controller);
        Assert.Same(foe, ready.Controller);
        Assert.False(target.IsTapped);
        Assert.False(target.HasEffectiveKeyword("Haste"));
        Assert.False(ready.HasEffectiveKeyword("Haste"));
    }

    [Theory]
    [InlineData("Mass Mutiny", 2)]
    [InlineData("Mass Mutiny", 4)]
    [InlineData("Molten Primordial", 2)]
    [InlineData("Molten Primordial", 4)]
    [Validates("Mass Mutiny", 1)]
    [Validates("Molten Primordial", 2)]
    public async Task OnlyTheSurvivingPicksAreReadiedAndGainHaste(string name, int seats)
    {
        using var game = Table.New(atLeast: seats);
        var foe = game.Players[^1];
        var target = Put(game, foe, "Grizzly Bears");
        var other = Put(game, game.Bob, "Grizzly Bears");
        var own = Put(game, game.Alice, "Grizzly Bears");
        target.Tap();
        other.Tap();
        own.Tap();
        game.SetTurn(game.Alice);
        var asked = new List<Player>();
        game.Script(game.Alice).OtherTargets = request =>
        {
            Assert.Equal(0, request.MinTargets);
            Assert.Equal(1, request.MaxTargets);
            Assert.DoesNotContain(own, request.LegalCandidates);
            var controller = Assert.Single(request.LegalCandidates.OfType<Permanent>()
                .Select(card => card.Controller).Distinct());
            asked.Add(Assert.IsAssignableFrom<Player>(controller));
            return request.LegalCandidates.Contains(target) ? [target] : [];
        };
        if (name == "Mass Mutiny") await Cast(game, name, "3RR");
        else
        {
            await game.EnterAsync(game.Alice, name);
            await game.ResolveAsync();
        }

        Assert.Equal(game.Players.Skip(1).Where(player => player == game.Bob || player == foe), asked);
        Assert.Same(game.Alice, target.Controller);
        Assert.False(target.IsTapped);
        Assert.True(target.HasEffectiveKeyword("Haste"));
        Assert.Same(game.Bob, other.Controller);
        Assert.True(other.IsTapped);
        Assert.True(own.IsTapped);
        Assert.False(own.HasEffectiveKeyword("Haste"));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(foe, target.Controller);
        Assert.False(target.IsTapped);
        Assert.False(target.HasEffectiveKeyword("Haste"));
    }
}
