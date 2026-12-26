using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ResolvingCastFromSetTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReplacementExileIncarnationCannotBeCastOrTakenAfterPaying(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var hit = game.Place(you, "Lightning Bolt", ZoneType.Library);
        var petal = game.Place(you, "Lotus Petal");
        game.Place(game.Players[^1], "Thalia, Guardian of Thraben");
        var casts = game.Record<SpellCastEvent>();
        ObjectRef replacement = default;
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueTargets([game.Bob]);
        game.Script(you).QueueMana(request =>
        {
            var offered = hit.Ref;
            game.Services.Zones.MoveCard(hit, ZoneType.Exile, ZoneType.Graveyard);
            game.Services.Zones.MoveCard(hit, ZoneType.Graveyard, ZoneType.Exile);
            replacement = hit.Ref;
            Assert.NotEqual(offered, replacement);
            return request.AnswerFrom([petal]);
        });

        await Enter(game, new EffectDef.ExileUntilNonlandCastOrHand(8));
        Assert.Single(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();

        Assert.True(replacement != default, $"The payment was not asked. The hit is in {hit.Zone}, with {casts.Count} casts.");
        Assert.Equal(ZoneType.Exile, hit.Zone);
        Assert.Equal(replacement, hit.Ref);
        Assert.Empty(casts);
    }

    // CR 400.7. The hand offer names no object to the cast itself, so its own check is the only one.
    [Theory]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Hand)]
    public async Task AHandCardThatLeftDuringTheChoiceIsNotCast(ZoneType end)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var bolt = game.Place(you, "Lightning Bolt", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        game.Script(you).QueueTargets([game.Bob]);
        game.Script(you).QueueFromHand(eligible =>
        {
            game.Services.Zones.MoveCard(bolt, ZoneType.Hand, ZoneType.Graveyard);
            if (end == ZoneType.Hand) game.Services.Zones.MoveCard(bolt, ZoneType.Graveyard, ZoneType.Hand);
            return Assert.Single(eligible);
        });

        await Enter(game, new EffectDef.CastFromHandForFree(3));
        await game.ResolveAsync();

        Assert.Empty(casts);
        Assert.Equal(end, bolt.Zone);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    private static Task<Permanent> Enter(TestGame game, EffectDef effect)
    {
        var definition = CardDefinition.Enchantment("Resolving cast fixture", "")
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf("this enchantment"), effect)).Build();
        return game.EnterAsync(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
    }
}
