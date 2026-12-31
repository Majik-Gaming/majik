using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using StackSpell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ReleasedSpellRulesInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RandomDiscardIsPaidBeforeTheSpellResolvesAndStaysPaidIfCountered(int seats)
    {
        var outcomes = new HashSet<string>(StringComparer.Ordinal);
        for (var seed = 1; seed <= 4; seed++)
        {
            var seat = new TestSeat(Deck: ScenarioKit.Library);
            var extra = seats == 4 ? seat : null;
            using var game = new TestGame(seat, seat, extra, dave: extra, seed: seed);
            var (you, foe) = (game.Alice, game.Players[^1]);
            var target = game.Place(foe, "Wall of Stone");
            var spell = game.Place(you, "Acceptable Losses", ZoneType.Hand);
            game.AddMana(you, "3R");
            Assert.False(await game.CastAsync(you, spell, target));
            Assert.Equal(ZoneType.Hand, spell.Zone);
            var fodder = new[] { "Plains", "Swamp", "Forest", "Island" }
                .Select(name => game.Place(you, name, ZoneType.Hand)).ToArray();
            var discards = game.Record<DiscardedEvent>();

            Assert.True(await game.CastAsync(you, spell, target));
            var discarded = Assert.Single(discards);
            Assert.True(discarded.WasCost);
            Assert.Contains(discarded.Card, fodder);
            outcomes.Add(discarded.Card.Name);
            Assert.Equal(ZoneType.Graveyard, discarded.Card.Zone);
            Assert.Equal(ZoneType.Stack, spell.Zone);
            await ScenarioKit.Cast(game, foe, "Counterspell", "UU", game.Services.Stack.Top!);
            await game.ResolveAsync();

            Assert.Equal(0, ((Permanent)target).MarkedDamage);
            Assert.Equal(ZoneType.Graveyard, spell.Zone);
            Assert.Equal(ZoneType.Graveyard, discarded.Card.Zone);
        }
        Assert.True(outcomes.Count > 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AShieldOfZeroStillDrawsAndAChargedShieldOnlyProtectsItsCaster(int seats)
    {
        foreach (var x in new[] { 0, 3 })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var (you, foe) = (game.Alice, game.Players[^1]);
            var draws = game.Record<CardDrawnEvent>();
            game.Script(you).QueueX(x);
            await ScenarioKit.Cast(game, you, "Festival of the Guildpact", x == 0 ? "W" : "3W");
            await game.ResolveAsync();
            Assert.Same(you, Assert.Single(draws).Player);

            await ScenarioKit.Cast(game, you, "Shock", "R", foe);
            await game.ResolveAsync();
            Assert.Equal(18, foe.LifeTotal);
            await ScenarioKit.Cast(game, foe, "Shock", "R", you);
            await game.ResolveAsync();
            Assert.Equal(x == 0 ? 18 : 20, you.LifeTotal);
            await ScenarioKit.Cast(game, foe, "Shock", "R", you);
            await game.ResolveAsync();
            Assert.Equal(x == 0 ? 16 : 19, you.LifeTotal);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AModeWithoutTargetsCannotSaveTheSpellFromAnIllegalChosenTarget(int seats)
    {
        // CR 608.2b, 700.2c: damage alone has no targets; choosing destruction adds the one relevant target.
        foreach (var both in new[] { false, true })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var caster = game.Alice;
            var opponent = game.Players[^1];
            var witness = (Permanent)game.Place(opponent, "Wall of Stone");
            var land = game.Place(opponent, "Forest");
            game.SetTurn(caster);
            var spell = game.Place(caster, "Avengers Disassembled", ZoneType.Hand);
            game.Script(caster).QueueModes(both ? [1, 0] : [0]);
            if (both) game.Script(caster).QueueTargets([land]);
            game.AddMana(caster, "1RR");

            Assert.True(await game.CastAsync(caster, spell));
            Assert.Equal(both ? 1 : 0, game.Script(caster).TargetRequestsSeen.Count);
            if (both) game.Leave(land, ZoneType.Exile);
            await game.ResolveAsync();

            Assert.Equal(both ? 0 : 3, witness.MarkedDamage);
            Assert.Equal(ZoneType.Graveyard, spell.Zone);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DestroyThenSearchStillSearchesForTheControllerOfAnIndestructibleLand(int seats)
    {
        // CR 608.2c, 702.12b: the search is a separate instruction.
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var caster = game.Alice;
        var opponent = game.Players[^1];
        var land = game.Place(opponent, "Darksteel Citadel");
        var basic = game.Place(opponent, "Forest", ZoneType.Library);
        game.SetTurn(caster);
        game.Script(caster).QueueModes([1]);
        game.Script(opponent).QueueYesNo(true);
        game.Script(opponent).QueueLibraryPick(options => options.Single(card => ReferenceEquals(card, basic)));

        await ScenarioKit.Cast(game, caster, "Avengers Disassembled", "1RR", land);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.True(Assert.IsAssignableFrom<Permanent>(basic).IsTapped);
        Assert.Contains(basic, opponent.Zones.Battlefield.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FightRequiresBothCreaturesAndAnExileModeNeedsItsGraveyardTarget(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var (you, foe) = (game.Alice, game.Players[^1]);
        game.SetTurn(you);
        var mine = game.Place(you, "Grizzly Bears");
        var theirs = game.Place(foe, "Air Elemental");
        var hits = game.Record<DamageDealtEvent>();
        var denial = game.Place(you, "Decisive Denial", ZoneType.Hand);
        game.AddMana(you, "GU");
        game.Script(you).QueueMode(0);
        game.Script(you).QueueTargets([mine]);
        game.Script(you).QueueTargets([theirs]);
        Assert.True(await game.CastAsync(you, denial));

        // CR 701.14b: losing a fighter stops both damage events.
        game.Leave(mine, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Empty(hits);

        // CR 608.2b: losing the graveyard target stops the subsequent draw.
        var gone = game.Place(foe, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(you).QueueMode(2);
        var draws = game.Record<CardDrawnEvent>();
        await ScenarioKit.Cast(game, you, "Glorious Decay", "1G", gone);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCardTo(gone, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Empty(draws);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AModalTaxIsOfferedAtResolutionAndOnlyAcceptsANoncreatureTarget(int seats)
    {
        foreach (var name in new[] { "Decisive Denial", "Theorix Charm" })
        foreach (var pay in new[] { false, true })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var (you, foe) = (game.Alice, game.Players[^1]);
            game.SetTurn(foe);
            var creature = await ScenarioKit.Cast(game, foe, "Grizzly Bears", "1G");
            var instant = await ScenarioKit.Cast(game, foe, "Shock", "R", you);
            var target = Assert.IsType<StackSpell>(game.Services.Stack.Top);
            var fight = name == "Decisive Denial";
            game.Script(you).QueueMode(fight ? 1 : 0);
            var tax = fight ? "3" : "2";
            game.AddMana(foe, tax);
            game.Script(foe).QueueYesNo(pay);
            await ScenarioKit.Cast(game, you, name, fight ? "GU" : "UB", target);

            Assert.False(foe.ManaPool.IsEmpty);
            var request = Assert.Single(game.Script(you).TargetRequestsSeen);
            Assert.Same(target, Assert.Single(request.LegalCandidates));
            Assert.Same(instant, target.Card);
            await game.ResolveAsync();

            Assert.Equal(pay ? 18 : 20, you.LifeTotal);
            Assert.Equal(pay, foe.ManaPool.IsEmpty);
            Assert.Equal(ZoneType.Battlefield, creature.Zone);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MillThenDrawFromAShortLibraryMillsEverythingAndTheDrawLosesTheGame(int seats)
    {
        using var game = Table.New(Variant.Plain, ["Island", "Swamp"], atLeast: seats);
        var caster = game.Alice;
        var milled = caster.Zones.Library.CardsView.ToArray();
        var moves = game.Record<CardMovedEvent>();
        game.Script(caster).QueueMode(2);
        await ScenarioKit.Cast(game, caster, "Theorix Charm", "UB");
        await game.ResolveAsync();

        Assert.Equal(milled, moves.Where(move => move is { FromZone: ZoneType.Library, ToZone: ZoneType.Graveyard })
            .Select(move => move.Card));
        Assert.True(caster.HasLost);
    }
}
