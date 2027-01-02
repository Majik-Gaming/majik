using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class CountedAmountReleaseEntryTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ExplosiveProdigyHasNoLegalTargetOnAnEmptyOpposingBoard(int seats)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        var ally = (Permanent)game.Place(you, "Grizzly Bears");
        game.Place(game.Players[^1], "Sol Ring");
        game.Script(you).OtherTargets = _ => throw new InvalidOperationException("No opposing creature can be named.");

        await game.EnterAsync(you, "Explosive Prodigy");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, ally.Zone);
        Assert.Equal(0, ally.MarkedDamage);
        Assert.Empty(game.Services.Stack.OnStack());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task VividCountsDistinctCurrentColorsAndCanLoseTheColorOfItsSource(int seats)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var victim = (Permanent)game.Place(foe, "Wall of Stone");
        game.Place(you, "Grizzly Bears");
        game.Place(you, "Qasali Pridemage");
        game.Place(you, "Island");
        game.Place(you, "Sol Ring");
        game.Script(you).QueueTargets([victim]);
        var prodigy = (Permanent)await game.EnterAsync(you, "Explosive Prodigy");
        game.Leave(prodigy, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(2, victim.MarkedDamage);

        var strider = (Permanent)await game.EnterAsync(you, "Shinestriker");
        game.Place(you, "Goblin Guide");
        var draws = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();
        Assert.True(strider.HasEffectiveKeyword("Flying"));
        Assert.Equal(4, draws.Count(draw => draw.Player == you));

        var drain = (Permanent)await game.EnterAsync(you, "Shimmercreep");
        game.Leave(strider, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.True(drain.HasEffectiveKeyword("Menace"));
        Assert.Equal(24, you.LifeTotal);
        Assert.All(game.Players.Skip(1), player => Assert.Equal(16, player.LifeTotal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GlisterBairnPumpsAnotherCreatureOnlyOnItsControllersTurn(int seats)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var bairn = (Permanent)game.Place(you, "Glister Bairn");
        var target = (Permanent)game.Place(you, "Grizzly Bears");
        var outsider = game.Place(foe, "Hill Giant");
        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal(target, Assert.Single(request.LegalCandidates));
            return [target];
        };
        game.SetTurn(foe);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Equal(2, target.GetEffectivePower());

        game.SetTurn(you, turn: 2);
        game.Script(you).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            game.Place(you, "Savannah Lions");
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Equal((5, 5), (target.GetEffectivePower(), target.GetEffectiveToughness()));
        Assert.Equal(1, bairn.GetEffectivePower());
        Assert.Equal(3, ((Permanent)outsider).GetEffectivePower());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KarnCountsOnlyColorsOfOtherArtifactsAndKithkeeperCanTapNewTokens(int seats)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        game.Place(you, "Sol Ring");
        game.Place(you, "Qasali Pridemage");
        var draws = game.Record<CardDrawnEvent>();
        var karn = (Permanent)await game.EnterAsync(you, "Karn, Gilded Guardian");
        game.Place(you, "Baleful Strix");
        await game.ResolveAsync();
        Assert.Equal(2, draws.Count(draw => draw.Player == you));
        Assert.True(karn.HasEffectiveKeyword("Vigilance"));
        Assert.True(karn.HasEffectiveKeyword("Trample"));

        var kithkeeper = (Permanent)await game.EnterAsync(you, "Kithkeeper");
        game.Place(you, "Goblin Guide");
        await game.ResolveAsync();
        var kithkin = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(5, kithkin.Length);
        Assert.All(kithkin, card => Assert.True(CurrentCharacteristics.HasSubtype(card, CardSubtype.Kithkin)));
        var payments = kithkin.Take(3).ToArray();
        game.Script(you).QueueChoice(_ => payments);
        var ability = Assert.Single(kithkeeper.Abilities.OfType<IActivatedAbility>());
        Assert.True(await game.ActivateAsync(you, ability));
        Assert.All(payments, card => Assert.True(card.IsTapped));
        await game.ResolveAsync();
        Assert.Equal((6, 3), (kithkeeper.GetEffectivePower(), kithkeeper.GetEffectiveToughness()));
        Assert.True(kithkeeper.HasEffectiveKeyword("Flying"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BishopCountsItsOwnVampiresAndJawsReadsBothSignsOfTheNewDifference(int seats)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.Place(you, "Child of Night");
        game.Place(foe, "Child of Night");
        game.Script(you).QueueTargets([foe]);
        await game.EnterAsync(you, "Bishop of the Bloodstained");
        game.Place(you, "Vampire Nighthawk");
        await game.ResolveAsync();
        Assert.Equal(17, foe.LifeTotal);

        game.Place(you, "Jaws of Defeat");
        foreach (var (power, toughness) in new[] { (8, 3), (3, 8) })
        {
            game.Script(you).QueueTargets([foe]);
            var entrant = (Permanent)await game.EnterAsync(you, "Grizzly Bears");
            game.Services.Effects.Register(PtEffects.BecomesPt(entrant, power, toughness));
            await game.ResolveAsync();
        }
        Assert.Equal(7, foe.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task IshkanahChecksDeliriumAgainAndCountsOnlyItsControllersSpiders(int seats)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        foreach (var name in new[] { "Forest", "Shock", "Grizzly Bears" }) game.Place(you, name, ZoneType.Graveyard);
        var fourth = game.Place(you, "Divination", ZoneType.Graveyard);
        var spider = (Permanent)await game.EnterAsync(you, "Ishkanah, Grafwidow");
        game.Services.Zones.MoveCard(fourth, ZoneType.Graveyard, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.DoesNotContain(you.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);

        game.Leave(spider, ZoneType.Exile);
        game.Place(you, "Divination", ZoneType.Graveyard);
        spider = (Permanent)await game.EnterAsync(you, "Ishkanah, Grafwidow");
        await game.ResolveAsync();
        Assert.True(spider.HasEffectiveKeyword("Reach"));
        Assert.Equal(3, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken));
        game.Place(foe, "Giant Spider");
        game.AddMana(you, "6B");
        Assert.True(await game.ActivateAsync(you, Assert.Single(spider.Abilities.OfType<IActivatedAbility>()), foe));
        game.Place(you, "Giant Spider");
        await game.ResolveAsync();
        Assert.Equal(15, foe.LifeTotal);
    }
}
