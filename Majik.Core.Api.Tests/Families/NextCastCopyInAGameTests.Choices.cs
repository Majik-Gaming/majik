using Majik.Bot;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class NextCastCopyInAGameTests
{
    [Theory]
    [InlineData(2, "Fire // Ice", "Fire", "1R")]
    [InlineData(4, "Fire // Ice", "Fire", "1R")]
    [InlineData(2, "Brightcap Badger // Fungus Frolic", "Fungus Frolic", "2G")]
    [InlineData(4, "Brightcap Badger // Fungus Frolic", "Fungus Frolic", "2G")]
    public async Task TheCounteredCastIsCopiedAsTheHalfOrFaceAnnounced(int seats, string name, string face, string mana)
    {
        using var game = Table(seats);
        var you = game.Alice;
        await ScenarioKit.Cast(game, you, "Doublecast", "RR");
        await game.ResolveAsync();
        var card = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, mana);
        var option = Assert.Single(CastOptions.Candidates(you, game.Context(you)),
            way => way.Card == card && way.Label.Contains(face, StringComparison.Ordinal));
        if (face == "Fire") game.Script(you).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [], AlternativeCost: option.Alternative)));
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        var copies = game.Record<SpellCopiedEvent>();
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", original);
        if (face == "Fire") game.Script(you).QueueTargets([]);
        await game.ResolveAsync();

        Assert.Equal(face, Assert.Single(copies).Spell.Card.Name);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfACounteredKickedCastRetainsTheKicker(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        await ScenarioKit.Cast(game, you, "Doublecast", "RR");
        await game.ResolveAsync();
        var burst = game.Place(you, "Burst Lightning", ZoneType.Hand);
        var kicker = PrintedCastCosts.Kicker(burst)!;
        game.AddMana(you, "4R");
        game.Script(you).QueueTargets([game.Bob]);
        var copies = game.Record<SpellCopiedEvent>();
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(burst, [], AdditionalCosts: [kicker])));
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", original);
        game.Script(you).QueueTargets([]);
        await game.ResolveAsync();

        var copy = Assert.IsType<Spell>(Assert.Single(copies).Spell);
        Assert.Equal(1, copy.TimesKicked);
        Assert.Equal(16, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChangingOneTargetKeepsBothAnnouncedDamageShares(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        await ScenarioKit.Cast(game, you, "Doublecast", "RR");
        await game.ResolveAsync();
        var arc = game.Place(you, "Arc Lightning", ZoneType.Hand);
        game.AddMana(you, "2R");
        game.Script(you).QueueTargets([game.Bob, you]);
        game.Script(you).QueueDamageDivision(1, 2);
        Assert.True(await game.CastAsync(you, arc));
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        var replacement = seats == 4 ? (object)game.Carol : game.Place(game.Bob, "Grizzly Bears");
        var copies = game.Record<SpellCopiedEvent>();
        game.Script(you).QueueTargets([]);
        game.Script(you).QueueTargets([replacement]);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", original);
        await game.ResolveAsync();

        var copy = Assert.IsType<Spell>(Assert.Single(copies).Spell);
        Assert.Equal(new[] { ((object)game.Bob, 1), (replacement, 2) },
            copy.ChosenDamageDivision!.Select(share => (share.Target, share.Amount)));
        Assert.Equal(20, you.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsWaitForAFollowUpAndRetargetTheCopiedMode(bool clientBot)
    {
        using var game = Table(4);
        var you = game.Alice;
        var setup = game.Place(you, "Doublecast", ZoneType.Hand);
        // An opponent's hand supplies no follow-up, even though the bot could pay for that spell.
        game.Place(game.Bob, "Abrade", ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(you, "Mountain");
        IPlayerAgent bot = clientBot
            ? BotSeat.Create(you, "Default", 1, "heuristic")
            : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe());
        var unused = await bot.ChoosePriorityActionAsync(game.Context(you));
        Assert.IsNotType<PriorityAction.CastSpell>(unused);
        var abrade = game.Place(you, "Abrade", ZoneType.Hand);
        var firstVictim = game.Place(game.Bob, "Grizzly Bears");
        var secondVictim = game.Place(game.Carol, "Hill Giant");
        var artifact = game.Place(game.Bob, "Sol Ring");
        var context = game.Context(you);
        var definition = context.SpellDefinitions!(setup, you)!;
        Assert.False(CastJudge.HasPayableAim(context, setup, definition));
        game.Place(you, "Mountain");
        Assert.True(CastJudge.HasPayableAim(game.Context(you), setup, definition));
        Assert.True(Assert.IsAssignableFrom<ICastJudgingAgent>(bot).WouldCast(game.Context(you), setup));

        game.AddMana(you, "RR");
        Assert.True(await game.CastAsync(you, setup));
        await game.ResolveAsync();
        game.Script(you).QueueMode(0);
        await CannotBeCounteredGames.Cast(game, you, abrade, "1R", firstVictim);
        var copies = game.Record<SpellCopiedEvent>();
        game.SetAgent(you, bot);
        await game.ResolveAsync();

        var copy = Assert.IsType<Spell>(Assert.Single(copies).Spell);
        Assert.Same(secondVictim, Assert.Single(copy.ChosenTargets));
        Assert.Equal(ZoneType.Graveyard, firstVictim.Zone);
        Assert.Equal(ZoneType.Graveyard, secondVictim.Zone);
        Assert.Equal(ZoneType.Battlefield, artifact.Zone);
    }
}
