using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cards whose own cost is lowered, played for what else they print, at two and four seats: each is cast for
/// exactly its lowered price in a player's game and its other lines are seen on the same object (CR 601.2f, 608.2).</summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("the lowered price and another line of the card seen together, at four seats too")]
public sealed class SelfCostReductionCardsInAGameTests
{
    private static readonly string[] Library = [.. Enumerable.Repeat("Island", 12)];

    private static TestGame NewGame(int seats) => new(new(Deck: Library), new(Deck: Library), seats > 2 ? new(Deck: Library) : null,
        dave: seats > 3 ? new(Deck: Library) : null, playersGame: true);

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name);
        card.ClearSummoningSickness();
        return card;
    }

    // Tapped, so that only the mana a test gives pays (CR 601.2g).
    private static List<Permanent> PutTapped(TestGame game, Player player, string name, int count)
    {
        var placed = Enumerable.Range(0, count).Select(_ => Put(game, player, name)).ToList();
        placed.ForEach(p => p.Tap());
        return placed;
    }

    /// <summary>One mana short is refused; the exact price is accepted and leaves nothing in the pool.</summary>
    private static async Task<Card> CastFor(TestGame game, Player caster, string name, int generic, string colours, params object[] targets)
    {
        var card = game.Place(caster, name, ZoneType.Hand);
        if (generic > 0)
        {
            game.AddMana(caster, $"{{{generic - 1}}}{colours}");
            if (targets.Length > 0) game.Script(caster).QueueTargets(targets);
            (await game.CastAsync(caster, card)).Should().BeFalse($"{name} costs {{{generic}}}{colours}");
            using (game.Game.EnterScope()) caster.EmptyManaPool();
            card.Zone.Should().Be(ZoneType.Hand);
        }

        game.AddMana(caster, (generic > 0 ? $"{{{generic}}}" : "") + colours);
        if (targets.Length > 0) game.Script(caster).QueueTargets(targets);
        (await game.CastAsync(caster, card)).Should().BeTrue($"{name} costs {{{generic}}}{colours}");
        caster.ManaPool.IsEmpty.Should().BeTrue();
        return card;
    }

    private static (int, int) Size(Permanent creature) => (creature.GetEffectivePower(), creature.GetEffectiveToughness());

    [Theory, InlineData(2), InlineData(4)]
    public async Task BroodstarIsAsLargeAsYourArtifactsAndDiesWithTheLast(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        var mine = PutTapped(game, game.Alice, "Mind Stone", 3);
        PutTapped(game, game.Players[^1], "Mind Stone", 4);

        var star = (Permanent)await CastFor(game, game.Alice, "Broodstar", 5, "{U}{U}");
        await game.ResolveAsync();
        Size(star).Should().Be((3, 3), "only your artifacts count (CR 604.3)");
        star.HasEffectiveKeyword("Flying").Should().BeTrue();

        game.Leave(mine[0], ZoneType.Graveyard);
        Size(star).Should().Be((2, 2));
        game.Leave(mine[1], ZoneType.Graveyard);
        game.Leave(mine[2], ZoneType.Graveyard);
        game.CheckStateBasedActions();
        star.Zone.Should().Be(ZoneType.Graveyard, "it is 0/0 (CR 704.5f)");
    }

    [Theory, InlineData(2, false), InlineData(4, false), InlineData(2, true), InlineData(4, true)]
    public async Task CurtainsCallDestroysBothTargetsOrTheOneStillThere(int seats, bool oneLeaves)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        var first = Put(game, game.Bob, "Grizzly Bears");
        var lonely = game.Place(game.Alice, "Curtains' Call", ZoneType.Hand);
        game.AddMana(game.Alice, "{5}{B}");
        game.Script(game.Alice).QueueTargets([first]);
        (await game.CastAsync(game.Alice, lonely)).Should().BeFalse("it needs two targets (CR 601.2c)");
        using (game.Game.EnterScope()) game.Alice.EmptyManaPool();

        var second = Put(game, game.Players[^1], "Hill Giant");
        var bystander = Put(game, game.Alice, "Hill Giant");
        await CastFor(game, game.Alice, "Curtains' Call", 5 - (seats - 1), "{B}", first, second);
        if (oneLeaves) game.Leave(first, ZoneType.Hand);
        await game.ResolveAsync();

        first.Zone.Should().Be(oneLeaves ? ZoneType.Hand : ZoneType.Graveyard);
        second.Zone.Should().Be(ZoneType.Graveyard, "a legal target is still destroyed (CR 608.2b)");
        bystander.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task SublimeExhalationDestroysEveryCreatureAndNothingElse(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        var creatures = game.Players.Select(p => Put(game, p, "Grizzly Bears")).ToList();
        var stone = Put(game, game.Bob, "Darksteel Relic");
        var land = Put(game, game.Bob, "Mutavault");

        await CastFor(game, game.Alice, "Sublime Exhalation", 6 - (seats - 1), "{W}");
        await game.ResolveAsync();

        creatures.Should().OnlyContain(c => c.Zone == ZoneType.Graveyard);
        stone.Zone.Should().Be(ZoneType.Battlefield);
        land.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData("Claws Out", "Alacrian Jaguar", 2, 2, 2), InlineData("Claws Out", "Alacrian Jaguar", 4, 2, 2)]
    [InlineData("Plated Onslaught", "Ornithopter", 2, 2, 1), InlineData("Plated Onslaught", "Ornithopter", 4, 2, 1)]
    public async Task TheTeamSpellRaisesTheCreaturesYouControlAsItResolvesUntilEndOfTurn(
        string name, string counted, int seats, int power, int toughness)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        var mine = PutTapped(game, game.Alice, counted, 2).Append(Put(game, game.Alice, "Hill Giant")).ToList();
        var theirs = game.Players.Skip(1).Select(p => Put(game, p, counted)).ToList();
        var (mineBefore, theirsBefore) = (mine.ConvertAll(Size), theirs.ConvertAll(Size));

        await CastFor(game, game.Alice, name, 1, "{W}{W}");
        await game.ResolveAsync();
        var late = Put(game, game.Alice, "Hill Giant");

        mine.ConvertAll(Size).Should().Equal(mineBefore.Select(s => (s.Item1 + power, s.Item2 + toughness)));
        theirs.ConvertAll(Size).Should().Equal(theirsBefore);
        Size(late).Should().Be((3, 3), "the set is fixed as the spell resolves (CR 611.2c)");
        await game.RunTurnAsync(game.Alice);
        mine.ConvertAll(Size).Should().Equal(mineBefore);
    }

    [Theory, InlineData(2, false), InlineData(4, false), InlineData(2, true), InlineData(4, true)]
    public async Task LensFlareDamagesACreatureInCombatForItsLoweredPrice(int seats, bool blocker)
    {
        using var game = NewGame(seats);
        PutTapped(game, game.Alice, "Mind Stone", 2);
        var victim = Put(game, game.Bob, "Wall of Stone");
        var bystander = Put(game, game.Players[^1], "Hill Giant");
        var other = TargetedDamageSpellGame.PutInCombat(game, victim, blocker, game.Alice);

        await CastFor(game, game.Alice, "Lens Flare", 2, "{W}", victim);
        game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.Should().BeEquivalentTo([victim, other]);
        await game.ResolveAsync();

        victim.MarkedDamage.Should().Be(5);
        (other.MarkedDamage, bystander.MarkedDamage).Should().Be((0, 0));
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task TravelTheOverworldCountsTownsAndDrawsFour(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        PutTapped(game, game.Alice, "Capital City", 2);
        PutTapped(game, game.Alice, "Island", 1);
        PutTapped(game, game.Bob, "Capital City", 1);

        await CastFor(game, game.Alice, "Travel the Overworld", 3, "{U}{U}");
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().HaveCount(4);
        game.Players.Skip(1).Should().OnlyContain(p => p.Zones.Hand.GetCards().Count() == 0);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task VoyageHomeDrawsThreeAndGainsThree(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        PutTapped(game, game.Alice, "Mind Stone", 2);

        await CastFor(game, game.Alice, "Voyage Home", 3, "{W}{U}");
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().HaveCount(3);
        game.Alice.LifeTotal.Should().Be(23);
        game.Players.Skip(1).Should().OnlyContain(p => p.Zones.Hand.GetCards().Count() == 0 && p.LifeTotal == 20);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task LeonardoStrikesTwice(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        PutTapped(game, game.Alice, "Ornithopter", 3);
        var leonardo = (Permanent)await CastFor(game, game.Alice, "Leonardo, Worldly Warrior", 4, "{W}");
        await game.ResolveAsync();
        leonardo.ClearSummoningSickness();

        var fought = await KeywordLines.Fight(game, game.Alice, game.Players[^1], [leonardo]);

        fought.DealtBy(leonardo, game.Players[^1]).Should().Be(10);
        game.Players[^1].LifeTotal.Should().Be(10);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task AmandaGraysonCountsVulcansAndALandOfYoursGivesTwoCounters(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        PutTapped(game, game.Alice, "Kolinahr Priest", 2);
        PutTapped(game, game.Bob, "Kolinahr Priest", 1);
        var amanda = (Permanent)await CastFor(game, game.Alice, "Amanda Grayson, Logic's Link", 1, "{G}");
        await game.ResolveAsync();
        var theirs = game.Players.Skip(1).Select(p => Put(game, p, "Grizzly Bears")).ToList();

        game.Script(game.Alice).QueueTargets([amanda]);
        await game.EnterAsync(game.Alice, "Forest");
        await game.ResolveAsync();

        amanda.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        Size(amanda).Should().Be((4, 5));
        game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.Should().NotIntersectWith(theirs, "a creature you control");
        await game.EnterAsync(game.Bob, "Forest");
        await game.ResolveAsync();
        amanda.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2, "that land is an opponent's");
    }

    [Theory]
    [InlineData("Scale of Chiss-Goria", 2, 0, 1), InlineData("Scale of Chiss-Goria", 4, 0, 1)]
    [InlineData("Tooth of Chiss-Goria", 2, 1, 0), InlineData("Tooth of Chiss-Goria", 4, 1, 0)]
    public async Task TheChissGoriaArtifactIsCastInAnOpponentsTurnAndTapsForItsBonus(string name, int seats, int power, int toughness)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Bob, StepStateType.End);
        PutTapped(game, game.Alice, "Mind Stone", 2);
        var bears = Put(game, game.Players[^1], "Grizzly Bears");

        var artifact = (Permanent)await CastFor(game, game.Alice, name, 1, "");
        await game.ResolveAsync();
        artifact.Zone.Should().Be(ZoneType.Battlefield);
        var ability = artifact.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility);
        (await game.ActivateAsync(game.Alice, ability, bears)).Should().BeTrue("an artifact that is no creature has no summoning sickness (CR 302.6)");
        artifact.IsTapped.Should().BeTrue();
        await game.ResolveAsync();

        Size(bears).Should().Be((2 + power, 2 + toughness));
        (await game.ActivateAsync(game.Alice, ability, bears)).Should().BeFalse("it is tapped");
        await game.RunTurnAsync(game.Alice);
        Size(bears).Should().Be((2, 2));
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task NyxbornBehemothCountsManaValuesAndSacrificesAnotherEnchantmentToStay(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        // Mana values 3 and 3; the enchantment creature and the opponent's enchantment add nothing.
        var anthem = Put(game, game.Alice, "Glorious Anthem");
        var prison = Put(game, game.Alice, "Ghostly Prison");
        Put(game, game.Alice, "Hopeful Eidolon");
        Put(game, game.Bob, "Ghostly Prison");
        var behemoth = (Permanent)await CastFor(game, game.Alice, "Nyxborn Behemoth", 4, "{G}{G}");
        await game.ResolveAsync();
        Size(behemoth).Should().Be((11, 11));
        behemoth.HasEffectiveKeyword("Trample").Should().BeTrue();

        var ability = behemoth.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility);
        game.AddMana(game.Alice, "{1}{G}");
        game.Script(game.Alice).QueueChoice(_ => [prison]);
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        prison.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();
        behemoth.HasEffectiveKeyword("Indestructible").Should().BeTrue();

        await CastFor(game, game.Alice, "Sublime Exhalation", 6 - (seats - 1), "{W}");
        await game.ResolveAsync();
        behemoth.Zone.Should().Be(ZoneType.Battlefield);
        await game.RunTurnAsync(game.Alice);
        behemoth.HasEffectiveKeyword("Indestructible").Should().BeFalse();

        // With no other enchantment it cannot be activated: it never sacrifices itself.
        game.Leave(anthem, ZoneType.Graveyard);
        game.AddMana(game.Alice, "{1}{G}");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse();
        behemoth.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task ValkyrieAerialUnitSurveilsTwoAsItEnters(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        PutTapped(game, game.Alice, "Mind Stone", 2);
        var top = game.Alice.Zones.Library.GetCards().Take(3).ToList();
        game.Script(game.Alice).QueueSurveilDecision(new([top[0]], [top[1]]));

        var unit = (Permanent)await CastFor(game, game.Alice, "Valkyrie Aerial Unit", 3, "{U}{U}");
        await game.ResolveAsync();

        unit.HasEffectiveKeyword("Flying").Should().BeTrue();
        new[] { top[0].Zone, top[1].Zone }.Should().BeEquivalentTo([ZoneType.Graveyard, ZoneType.Library]);
        top[2].Zone.Should().Be(ZoneType.Library);
        game.Players.Skip(1).Should().OnlyContain(p => !p.Zones.Graveyard.GetCards().Any());
    }

    /// <summary>CR 109.5, 601.2f: another player's card is priced by what the player casting it controls.</summary>
    [Theory, InlineData(2), InlineData(4)]
    public async Task AnotherPlayersSpellCountsWhatItsCasterControls(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        PutTapped(game, game.Alice, "Mind Stone", 1);
        PutTapped(game, game.Bob, "Mind Stone", 4);
        var spell = game.Place(game.Bob, "Thoughtcast", ZoneType.Exile);
        ExilePlayPermission.Grant(spell, game.Alice, PermittedCastPrice.ItsManaCost);

        (await Try("{2}{U}")).Should().BeFalse("only Alice's one artifact counts");
        (await Try("{3}{U}")).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(2);
        game.Bob.Zones.Graveyard.GetCards().Should().Contain(spell);

        async Task<bool> Try(string funds)
        {
            game.AddMana(game.Alice, funds);
            var way = PlayPermissions.Casts(game.Alice, game.Players, game.Alice, 1).Single(w => w.Card == spell);
            var cast = await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [], AlternativeCost: way.Cost)
            {
                ZonePermissionId = way.Id,
            });
            using (game.Game.EnterScope()) game.Alice.EmptyManaPool();
            return cast;
        }
    }

    /// <summary>CR 118.9a, 601.2f: a spell cast without paying its mana cost still owes an increase, and its own reduction
    /// takes that off, never below nothing.</summary>
    [Theory, InlineData(0), InlineData(1), InlineData(3)]
    public async Task AFreeCastOwesATaxOnlyUntilItsOwnReductionTakesItOff(int artifacts)
    {
        using var game = NewGame(2);
        game.SetTurn(game.Alice);
        PutTapped(game, game.Alice, "Mind Stone", artifacts);
        Put(game, game.Bob, "Thalia, Guardian of Thraben");
        var spell = game.Place(game.Alice, "Thoughtcast", ZoneType.Exile);
        ExilePlayPermission.Grant(spell, game.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        var way = PlayPermissions.Casts(game.Alice, game.Players, game.Alice, 1).Single(w => w.Card == spell).Cost;

        CostReduction.TotalCost(spell, game.Alice, game.Players, way).TotalValue.Should().Be(artifacts == 0 ? 1 : 0);
        if (artifacts == 0)
        {
            (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeFalse("Thalia asks {1}");
            game.AddMana(game.Alice, "{1}");
        }

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }
}
