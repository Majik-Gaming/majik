using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.StateMachine;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Compares the bot combat forecast with real damage recipients, amounts, strike steps, and deaths.")]
public sealed class JoinedCombatForecastInAGameTests(ITestOutputHelper output)
{
    [Fact]
    public async Task TheForecastMatchesTheDamageAndDeathsInPlayedCombats()
    {
        var cohort = CardRecords.All.Values
            .Where(record => record.Lines.Any(line => line.ProvedBy.Any(proof =>
                proof.StartsWith("family:static-damage-prevention(", StringComparison.Ordinal)
                || proof.StartsWith("family:triggered(watched-event;", StringComparison.Ordinal)
                    && (line.Text.Contains("blocks", StringComparison.Ordinal)
                        || line.Text.Contains("becomes blocked", StringComparison.Ordinal)
                        || line.Text.Contains("creature dies", StringComparison.Ordinal)))))
            .OrderBy(record => record.Card, StringComparer.Ordinal)
            .Select(record => (record.Card, Definition: DefinitionOf(record.Card)))
            .Where(card => card.Definition?.Faces.Count == 1).ToArray();
        var creatures = cohort.Where(card =>
        {
            var face = card.Definition!.Faces[0];
            return face.Printed.Types.Contains(CardType.Creature)
                && face.Abilities.Any(ability => ability is StaticDamagePreventionDef
                    || ability is TriggeredAbilityDef frame && BlockKeywordForecast.SizeChange(frame) is not null)
                && face.Abilities.All(ability => ability is StaticDamagePreventionDef or AbilityDef.Keyword
                    || ability is TriggeredAbilityDef frame && BlockKeywordForecast.SizeChange(frame) is not null);
        }).ToArray();
        var wards = cohort.Where(card =>
        {
            var face = card.Definition!.Faces[0];
            return face.Printed.Types.Contains(CardType.Artifact) && !face.Printed.Types.Contains(CardType.Creature)
                && face.Abilities.OfType<StaticDamagePreventionDef>().Any();
        }).ToArray();
        var departures = cohort.Where(card =>
        {
            var face = card.Definition!.Faces[0];
            return face.Printed.Types.Contains(CardType.Artifact) && !face.Printed.Types.Contains(CardType.Creature)
                && face.Abilities.Any(ability => ability is TriggeredAbilityDef
                {
                    When: TriggerDef.ObjectLeaves,
                    Effect: EffectDef.DealDamage { Recipient: Affected.TriggeringPermanentController, Amount: QuantityDef.Fixed }
                });
        }).ToArray();
        Assert.NotEmpty(creatures);
        Assert.NotEmpty(wards);
        Assert.NotEmpty(departures);
        // The projection covers deterministic size and prevention abilities. Other block triggers
        // such as Chambered Nautilus's optional draw and Leery Fogbeast's newly installed turn
        // shield are outside this matrix. The forecast uses the default combat damage division.
        using (var preventionGame = Seats(2))
        {
            var pump = DefinitionOf("Giant Badger")!.Faces[0].Abilities.OfType<TriggeredAbilityDef>().Single();
            var cleric = new WatchedCreatureFixtures.Creature(2, 2, Type: CardSubtype.Cleric)
                .Place(preventionGame, preventionGame.Alice, pump);
            Put(preventionGame, preventionGame.Alice, DefinitionOf("Daunting Defender")!);
            var attacker = Fixture(preventionGame, preventionGame.Bob, 4, 8);
            await Compare(preventionGame, attacker, preventionGame.Alice,
                new BlockPlan([new(cleric, attacker)]), "one point of prevention after the blocker grows");
        }

        var count = 0;
        foreach (var (name, definition) in creatures)
        for (var profile = 0; profile < 8; profile++)
        {
            using var game = Seats(2);
            var printed = Put(game, game.Alice, definition!);
            var attacker = Fixture(game, game.Bob, 2 + profile, 5, profile switch
            {
                0 => "Deathtouch",
                1 => "First strike",
                2 => "Double strike",
                3 or 6 => "Trample",
                5 => "Infect",
                _ => null,
            });
            if (!BlockLegality.CanBlock(printed, attacker, game.Services.Effects)) continue;
            if (profile == 4 && printed.GetEffectiveToughness() > 1) printed.MarkDamage(1);
            Put(game, game.Alice, wards[profile % wards.Length].Definition!);
            Put(game, game.Alice, departures[profile % departures.Length].Definition!);
            var plan = profile >= 6
                ? new BlockPlan([new(printed, attacker), new(Fixture(game, game.Alice, 1, 3), attacker)])
                : new BlockPlan([new(printed, attacker)]);
            await Compare(game, attacker, game.Alice, plan, $"{name}, profile {profile}");
            count++;
        }
        foreach (var (name, definition) in creatures)
        {
            using var game = Seats(2);
            var attacker = Put(game, game.Bob, definition!);
            if (!BlockLegality.CanAttackAfterUntap(attacker, game.Services.Effects, withHaste: true)) continue;
            var blocker = (Permanent)game.Place(game.Alice, "Fog Bank");
            if (!BlockLegality.CanBlock(blocker, attacker, game.Services.Effects)) continue;
            await Compare(game, attacker, game.Alice, new BlockPlan([new(blocker, attacker)]), $"{name} attacks into Fog Bank");
            count++;
        }
        output.WriteLine($"Compared {count} combats from {creatures.Length} creature records, {wards.Length} wards and {departures.Length} departure sources.");
        Assert.True(count >= 150);

        using var walkerGame = Seats(2);
        var walker = (Permanent)await walkerGame.EnterAsync(walkerGame.Alice, "Jace Beleren");
        var trampler = Put(walkerGame, walkerGame.Bob, CardDefinition.Creature("Fixture Trampler", "", 5, 5)
            .WithKeyword("Trample").WithKeyword("Double strike").Build());
        var wall = (Permanent)walkerGame.Place(walkerGame.Alice, "Fog Bank");
        await Compare(walkerGame, trampler, walker, new BlockPlan([new(wall, trampler)]), "first-strike trample destroys the attacked planeswalker");

        using var regenerationGame = Seats(2);
        var striker = Fixture(regenerationGame, regenerationGame.Bob, 3, 3, "Double strike");
        var regenerator = Fixture(regenerationGame, regenerationGame.Alice, 2, 2);
        regenerator.AddRegenerationShield();
        await Compare(regenerationGame, striker, regenerationGame.Alice,
            new BlockPlan([new(regenerator, striker)]), "first-strike damage removes a regenerated blocker from combat");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsKeepTheBlockThatDoesNotTriggerDingusStaff(bool shipped)
    {
        using var game = Seats(2);
        game.Alice.LoseLife(18);
        game.Place(game.Alice, "Dingus Staff");
        var blocker = (Permanent)game.Place(game.Alice, "Fog Bank");
        blocker.MarkDamage(1);
        var attacker = Fixture(game, game.Bob, 1, 8);
        var plan = await Blocks(game, shipped, attacker, blocker);
        Assert.Equal(new BlockerDeclaration(blocker, attacker), Assert.Single(plan.Blockers));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsNeedTheGrowthAndTheOnePointOfPrevention(bool shipped)
    {
        foreach (var (grows, ward) in new[] { (true, true), (true, false), (false, true) })
        {
            using var game = Seats(2);
            var pump = grows ? DefinitionOf("Giant Badger")!.Faces[0].Abilities.OfType<TriggeredAbilityDef>().Single() : null;
            var blocker = new WatchedCreatureFixtures.Creature(2, 2, "{5}{W}", CardSubtype.Cleric)
                .Place(game, game.Alice, pump);
            if (ward) game.Place(game.Alice, "Daunting Defender");
            var attacker = Fixture(game, game.Bob, 4, 8);
            var plan = await Blocks(game, shipped, attacker, blocker);
            Assert.Equal(grows && ward, plan.Blockers.Count == 1);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsKeepTheirCreatureWhenArmorStopsTheOnlyLethalHit(bool shipped)
    {
        using var game = Seats(2);
        game.Alice.LoseLife(19);
        game.Place(game.Alice, "Urza's Armor");
        var blocker = Fixture(game, game.Alice, 0, 1);
        var attacker = Fixture(game, game.Bob, 1, 5);
        Assert.Empty((await Blocks(game, shipped, attacker, blocker)).Blockers);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAttacksAloneBonusMeetsTheBlockersPrintedGrowth(bool shipped)
    {
        using var game = Seats(2);
        game.Alice.LoseLife(16);
        game.Place(game.Bob, "Angelic Exaltation");
        var attacker = Fixture(game, game.Bob, 3, 3);
        var blocker = (Permanent)game.Place(game.Alice, "Giant Badger");
        var attacks = new AttackerDeclaration[] { new(attacker, game.Alice) };
        var forecast = WatchedCombatForecast.For(game.Bob)!;
        forecast.Declaration(attacks, out var changes);
        Assert.Equal(new AttackChange(1, 1), changes![attacker]);
        var net = SacrificeTradePolicy.GiveUpValue(blocker) - SacrificeTradePolicy.GiveUpValue(attacker);
        Assert.Equal((Math.Min(4, net), false), new DeclaredAttackBlocks(game.Alice).Estimate(attacks, changes));
        game.SetAgent(game.Alice, Bot(game.Alice, shipped));
        var hits = game.Record<CombatDamageDealtEvent>();
        game.Script(game.Bob).QueueAttackers(new CombatPlan(attacks));
        await game.RunTurnAsync(game.Bob);
        Assert.Equal(4, Assert.Single(hits, hit => hit.TargetCard == blocker).Amount);
        Assert.Equal(4, Assert.Single(hits, hit => hit.TargetCard == attacker).Amount);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task TheDepartureForecastCountsMarkedDamageOnceAndUsesTheDeclarationAndWard(bool declaration, bool ward)
    {
        using var game = Seats(2);
        game.Bob.LoseLife(18);
        game.Place(game.Alice, "Dingus Staff");
        if (declaration) game.Place(game.Bob, "Angelic Exaltation");
        if (ward) game.Place(game.Bob, "Daunting Defender");
        var attacker = new WatchedCreatureFixtures.Creature(2, declaration ? 3 : 4, Type: CardSubtype.Cleric).Place(game, game.Bob);
        attacker.MarkDamage(1);
        var blocker = Fixture(game, game.Alice, 3, 6);
        var attack = new CombatPlan([new(attacker, game.Alice)]);
        Assert.Equal(ward, DepartureAttacks.KeepHome(game.Bob, attack).Attackers.Count == 1);

        game.Script(game.Bob).QueueAttackers(attack);
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
        await game.RunTurnAsync(game.Bob);
        Assert.Equal(ward, attacker.IsPresentOnBattlefield);
        Assert.Equal(ward, game.Bob.LifeTotal == 2);
    }

    [Fact]
    public async Task TheAlternateDepartureSearchSkipsTheLethalBlockTrigger()
    {
        using var game = Seats(2);
        game.Alice.LifeTotal = 5;
        game.Place(game.Bob, "Dingus Staff");
        var when = new TriggerDef.BlockChange(TriggerDef.BlockEventKind.BecomesBlocked,
            new ObjectFilter.HasCardType(CardType.Creature), PrintedReference: "Fixture Costly Attacker") { PerPair = true };
        var cost = new TriggeredAbilityDef(when,
            new EffectDef.LoseLife(LifeLosers.ThatCreaturesController, new QuantityDef.Fixed(5)));
        var lethal = Put(game, game.Bob, CardDefinition.Creature("Fixture Costly Attacker", "", 2, 1).WithAbility(cost).Build());
        var heavy = Fixture(game, game.Bob, 3, 4);
        var harmless = Fixture(game, game.Bob, 2, 1);
        var survivor = Fixture(game, game.Alice, 1, 3);
        var chump = Fixture(game, game.Alice, 0, 2);
        var request = new BlockRequest(game.Alice, [lethal, heavy, harmless], [survivor, chump]);
        await Declare(game, game.Bob, (lethal, game.Alice), (heavy, game.Alice), (harmless, game.Alice));
        Assert.True(BlockChangeValue.BlockLoses(game.Alice, survivor, lethal));

        var plan = DepartureBlocks.KeepAlive(game.Context(game.Alice), request, new BlockPlan([new(survivor, heavy)]));
        Assert.Equal([new BlockerDeclaration(survivor, harmless), new BlockerDeclaration(chump, heavy)], plan.Blockers);
        game.Game.Combat!.DeclareBlockers(plan.Blockers);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Bob);
        await game.ResolveAsync();
        Assert.Equal(5, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public async Task MinefieldDamageMarksTheBlockerWithoutReducingItsToughness(bool ward, int marked)
    {
        using var game = Seats(2);
        game.Place(game.Bob, "Powerstone Minefield");
        game.Place(game.Bob, "Doran, the Siege Tower");
        if (ward) game.Place(game.Alice, "Daunting Defender");
        var attacker = Fixture(game, game.Bob, 0, 8);
        var blocker = new WatchedCreatureFixtures.Creature(0, 2, Type: CardSubtype.Cleric).Place(game, game.Alice);
        if (marked > 0) blocker.MarkDamage(marked);
        var plan = new BlockPlan([new(blocker, attacker)]);
        var forecast = CombatExchangeForecast.Play(game.Alice, [attacker], plan);
        Assert.Equal(ward && marked == 0 ? 2 : 0, forecast.Hits.Where(hit => hit.Source == blocker).Sum(hit => hit.Amount));
        await Compare(game, attacker, game.Alice, plan, "Minefield against a Cleric that assigns damage by toughness");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoBlockersPayTheirOwnBlockPriceThroughTheSameShield(bool ward)
    {
        using var game = Seats(2);
        game.Alice.LifeTotal = 2;
        game.Place(game.Bob, "Battle Strain");
        if (ward) game.Place(game.Alice, "Urza's Armor");
        var attacker = Fixture(game, game.Bob, 0, 8);
        var one = Fixture(game, game.Alice, 1, 3);
        var two = Fixture(game, game.Alice, 1, 3);
        var request = new BlockRequest(game.Alice, [attacker], [one, two]);
        await Declare(game, game.Bob, (attacker, game.Alice));
        var proposed = new BlockPlan([new(one, attacker), new(two, attacker)]);
        Assert.False(BlockChangeValue.BlockLoses(game.Alice, one, attacker));
        Assert.False(BlockChangeValue.BlockLoses(game.Alice, two, attacker));
        Assert.Equal(ward ? 0 : 2, CombatExchangeForecast.Play(game.Alice, [attacker], proposed, priceBlocks: true).BlockLifeCost);
        var plan = BlockChangeValue.Choose(game.Context(game.Alice), request, proposed);
        Assert.Equal(ward, plan.Blockers.Count == 2);
        game.Game.Combat!.DeclareBlockers(plan.Blockers);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Bob);
        await game.ResolveAsync();
        Assert.True(game.Alice.LifeTotal > 0);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ADoubledHitIsNoSafeBlockForAWatcherOfItsOwnDamage(bool shipped, bool doubled)
    {
        using var game = Seats(2);
        if (doubled) game.Place(game.Bob, "Gratuitous Violence");
        var wall = (Permanent)game.Place(game.Alice, "Wall of Hope");
        var attacker = Fixture(game, game.Bob, 2, 5);
        Assert.Equal(doubled, DamageReceivedWorth.OfSafeBlock(wall, attacker) is null);
        Assert.Equal(!doubled, (await Blocks(game, shipped, attacker, wall)).Blockers.Count == 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoBotBlocksForAPlaneswalkerWhenTheDoubledHitCostsItTheGame(bool shipped)
    {
        using var game = Seats(2);
        game.Alice.LifeTotal = 5;
        game.Place(game.Bob, "Gratuitous Violence");
        var walker = (Permanent)await game.EnterAsync(game.Alice, "Jace Beleren");
        var pup = (Permanent)game.Place(game.Alice, "Jackal Pup");
        var attacker = Fixture(game, game.Bob, 3, 1);
        // CR 120.3, 616.1: the Pup is dealt 6, and its controller 6 for it.
        Assert.Equal(6, DamageEventCombatRisk.ForBlock(game.Alice, pup, attacker));
        Assert.True(DamageEventCombatRisk.BlockLoses(game.Alice, pup, attacker));
        await Declare(game, game.Bob, (attacker, walker));
        var plan = await Bot(game.Alice, shipped).DeclareBlockersAsync(game.Context(game.Alice), [attacker], [pup]);
        Assert.Empty(plan.Blockers);
    }

    [Theory]
    [InlineData(false, "", 2)]
    [InlineData(true, "", 2)]
    [InlineData(false, "Urza's Armor", 1)]
    [InlineData(true, "Urza's Armor", 1)]
    [InlineData(false, "Dictate of the Twin Gods", 4)]
    [InlineData(true, "Dictate of the Twin Gods", 4)]
    public async Task TheLossForADeathIsWhatStillArrives(bool shipped, string table, int loss)
    {
        foreach (var life in new[] { loss, loss + 1 })
        {
            using var game = Seats(2);
            game.Alice.LifeTotal = life;
            game.Place(game.Bob, "Dingus Staff");
            if (table != "") game.Place(game.Alice, table);
            var walker = (Permanent)await game.EnterAsync(game.Alice, "Jace Beleren");
            var blocker = Fixture(game, game.Alice, 2, 2);
            var attacker = Fixture(game, game.Bob, 2, 2);
            var watched = game.Services.Triggers.WatchedDeparture(blocker, game.Alice);
            Assert.Equal((loss, life == loss), (watched.LifeLost, watched.LosesGame()));
            Assert.Equal(life == loss, DepartureWatchValue.BlockLoses(game.Alice, blocker, attacker));
            await Declare(game, game.Bob, (attacker, walker));
            var plan = await Bot(game.Alice, shipped).DeclareBlockersAsync(game.Context(game.Alice), [attacker], [blocker]);
            if (life == loss) Assert.Empty(plan.Blockers);
        }

        using var played = Seats(2);
        played.Place(played.Bob, "Dingus Staff");
        if (table != "") played.Place(played.Alice, table);
        var hit = Fixture(played, played.Bob, 2, 9);
        played.Script(played.Bob).QueueAttackers(new CombatPlan([new(hit, played.Alice)]));
        played.Script(played.Alice).QueueBlockers(new BlockPlan([new(Fixture(played, played.Alice, 0, 1), hit)]));
        await played.RunTurnAsync(played.Bob);
        Assert.Equal(20 - loss, played.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABlockedDoubleStrikerLeavesTheOtherAttackersLethal(bool shipped)
    {
        using var game = Seats(2);
        game.Alice.LifeTotal = 8;
        // Its ability puts the forecast of block changes to work for every creature on the table.
        ((Permanent)game.Place(game.Bob, "Giant Badger")).Tap();
        var striker = Fixture(game, game.Bob, 5, 9, "Double strike");
        var second = Fixture(game, game.Bob, 4, 9);
        var third = Fixture(game, game.Bob, 4, 9);
        Permanent[] chumps = [Fixture(game, game.Alice, 0, 1), Fixture(game, game.Alice, 0, 1)];
        await Declare(game, game.Bob, (striker, game.Alice), (second, game.Alice), (third, game.Alice));
        var plan = await Bot(game.Alice, shipped).DeclareBlockersAsync(game.Context(game.Alice), [striker, second, third], chumps);
        game.Game.Combat!.DeclareBlockers(plan.Blockers);
        Assert.True(CombatExchangeForecast.Play(game.Alice, [striker, second, third], plan).Hits
            .Where(hit => hit.Recipient == game.Alice).Sum(hit => hit.Amount) < game.Alice.LifeTotal);
    }

    [Fact]
    public void OrdinaryPairsAllocateNothingAndStandingPreventionUsesTheDecisionMemo()
    {
        using var game = Seats(2);
        var attacker = Fixture(game, game.Bob, 4, 8);
        var blocker = Fixture(game, game.Alice, 2, 4);
        var searches = 0;
        game.Services.Replacements.MeasureDamagePreview = () => searches++;
        var hash = 0;
        var reference = 0;
        var (baseline, forecast) = AllocationMeasurement.MeasurePairedBytes(
            () => reference = attacker.CombatDamagePower() - blocker.CombatDamagePower(),
            () =>
            {
                var duel = BlockKeywordForecast.ForPair(attacker, blocker);
                hash = duel.AttackDamage(attacker) - duel.BlockDamage(blocker);
            });
        Assert.Equal(reference, hash);
        Assert.Equal(baseline.RequireClean(), forecast.RequireClean());
        Assert.Equal(0, searches);

        var ward = (Permanent)game.Place(game.Alice, "Daunting Defender");
        using var memo = StandingDamageForecast.BeginCombatDecision(game.Alice);
        for (var i = 0; i < 100; i++)
            Assert.Equal(3, BlockKeywordForecast.ForPair(attacker, ward).AttackDamage(attacker));
        Assert.Equal(1, searches);
        output.WriteLine($"Ordinary allocation {forecast.RequireClean()} bytes, {searches} replacement search for 100 identical warded packets.");
    }

    [Theory]
    [InlineData("Pariah", false)]
    [InlineData("Pariah", true)]
    [InlineData("Palisade Giant", false)]
    [InlineData("Veteran Bodyguard", false)]
    public async Task RedirectedFirstStrikeMatchesTheRecipientsAndDeathsInAPlayedCombat(string name, bool attackingHost)
    {
        using var game = Seats(2);
        var attacker = Put(game, game.Bob, CardDefinition.Creature("Trampling striker", "", 7, 7)
            .WithKeyword("First strike").WithKeyword("Trample").Build());
        var badger = (Permanent)game.Place(game.Alice, "Giant Badger");
        var replacement = (Permanent)game.Place(game.Alice, name);
        var sink = replacement;
        if (name == "Pariah")
        {
            sink = Fixture(game, attackingHost ? game.Bob : game.Alice, 0, 3);
            replacement.AttachTo(sink);
        }
        var unblocked = name == "Veteran Bodyguard" ? Fixture(game, game.Bob, 5, 7, "First strike") : null;

        var forecast = await Compare(game, attacker, game.Alice, new BlockPlan([new(badger, attacker)]), name, unblocked, sink);

        Assert.Contains(sink, forecast.Departures.Take(forecast.EarlyDeaths));
        Assert.Equal(name != "Palisade Giant", !badger.IsPresentOnBattlefield);
        Assert.Equal(name == "Veteran Bodyguard" ? 3 : 0, forecast.Hits.Where(hit => hit.Recipient == game.Alice).Sum(hit => hit.Amount));
        Assert.Equal(name switch { "Pariah" => 3, "Palisade Giant" => 7, _ => 5 },
            forecast.Hits.Where(hit => hit.Recipient == sink && hit.FirstStrike).Sum(hit => hit.Amount));
        Assert.Equal(name == "Palisade Giant" ? 4 : 0, forecast.Hits.Where(hit => hit.Source == badger).Sum(hit => hit.Amount));
    }

    [Fact]
    public async Task ARedirectedBlockTriggerKillsPariahsHostBeforeFirstStrike()
    {
        using var game = Seats(2);
        var attacker = Put(game, game.Bob, CardDefinition.Creature("Trampling striker", "", 7, 7)
            .WithKeyword("First strike").WithKeyword("Trample").Build());
        var badger = (Permanent)game.Place(game.Alice, "Giant Badger");
        var sink = Fixture(game, game.Alice, 0, 1);
        ((Permanent)game.Place(game.Alice, "Pariah")).AttachTo(sink);
        game.Place(game.Bob, "Battle Strain");

        var forecast = await Compare(game, attacker, game.Alice, new BlockPlan([new(badger, attacker)]), "Battle Strain",
            witness: sink, priceBlocks: true);

        Assert.Equal(0, forecast.BlockLifeCost);
        Assert.Contains(sink, forecast.Departures.Take(forecast.EarlyDeaths));
        Assert.Contains(new CombatExchangeForecast.Hit(attacker, game.Alice, 3, true), forecast.Hits);
    }

    [Fact]
    public async Task ARedirectedBlockTriggerMakesFirstStrikeLethalToTheGiant()
    {
        using var game = Seats(2);
        var attacker = Put(game, game.Bob, CardDefinition.Creature("Trampling striker", "", 5, 7)
            .WithKeyword("First strike").WithKeyword("Trample").Build());
        var badger = (Permanent)game.Place(game.Alice, "Giant Badger");
        var giant = (Permanent)game.Place(game.Alice, "Palisade Giant");
        game.Place(game.Bob, "Powerstone Minefield");

        var forecast = await Compare(game, attacker, game.Alice, new BlockPlan([new(badger, attacker)]), "Powerstone Minefield",
            witness: giant);

        Assert.Contains(giant, forecast.Departures.Take(forecast.EarlyDeaths));
        Assert.Contains(new CombatExchangeForecast.Hit(attacker, giant, 4, true), forecast.Hits);
        Assert.Contains(new CombatExchangeForecast.Hit(attacker, giant, 1, true), forecast.Hits);
        Assert.Contains(new CombatExchangeForecast.Hit(badger, attacker, 4, false), forecast.Hits);
    }

    [Fact]
    public async Task TreacherousLinkLeavesBindingAgonySilentAndLetsFynnSeeThePlayerHit()
    {
        using var game = Seats(4);
        var attacker = Fixture(game, game.Bob, 4, 8, "Deathtouch");
        var blocker = Fixture(game, game.Alice, 1, 5);
        ((Permanent)game.Place(game.Bob, "Treacherous Link")).AttachTo(blocker);
        ((Permanent)game.Place(game.Bob, "Binding Agony")).AttachTo(blocker);
        game.Place(game.Bob, "Fynn, the Fangbearer");

        var forecast = await Compare(game, attacker, game.Alice, new BlockPlan([new(blocker, attacker)]),
            "Treacherous Link redirects the combat packet");

        Assert.Contains(new CombatExchangeForecast.Hit(attacker, game.Alice, 4, false), forecast.Hits);
        Assert.DoesNotContain(forecast.Hits, hit => hit.Recipient == blocker);
        Assert.Equal(16, game.Alice.LifeTotal);
        Assert.Equal(2, game.Alice.PoisonCounters);
    }

    [Theory]
    [InlineData("", 2)]
    [InlineData("Gratuitous Violence", 4)]
    [InlineData("Urza's Armor", 1)]
    [InlineData("Pariah", 0)]
    public async Task TheDamageAWatcherDealsIsWhatStillArrives(string table, int loss)
    {
        using var game = Seats(2);
        var attacker = Fixture(game, game.Bob, 2, 9);
        var blocker = Fixture(game, game.Alice, 0, 6);
        ((Permanent)game.Place(game.Bob, "Spiteful Shadows")).AttachTo(blocker);
        if (table != "")
        {
            var replacement = (Permanent)game.Place(game.Alice, table);
            if (table == "Pariah") replacement.AttachTo(Fixture(game, game.Alice, 0, 9));
        }

        // CR 614.1: the blocker's own damage to its controller is doubled, reduced and moved like any other.
        Assert.Equal(loss, DamageEventCombatRisk.ForBlock(game.Alice, blocker, attacker));
        if (loss > 2)
        {
            game.Alice.LifeTotal = loss;
            foreach (var shipped in new[] { false, true })
                Assert.Empty((await Bot(game.Alice, shipped).DeclareBlockersAsync(game.Context(game.Alice), [attacker], [blocker])).Blockers);
            game.Alice.LifeTotal = 20;
        }
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
        await game.RunTurnAsync(game.Bob);
        Assert.Equal(20 - loss, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData("", 2, 0)]
    [InlineData("Infect", 0, 2)]
    [InlineData("Toxic", 2, 1)]
    [InlineData("Deathtouch", 2, 2)]
    public async Task AMovedHitCostsItsPlayerLifeAndPoisonOnceEach(string keyword, int life, int poison)
    {
        using var game = Seats(4);
        var definition = CardDefinition.Creature("Striker", "", 2, 9);
        if (keyword == "Toxic") definition.WithAbility(new Majik.Core.Layers.AbilityDef.Keyword("Toxic") { Value = 1 });
        else if (keyword != "") definition.WithKeyword(keyword);
        var attacker = Put(game, game.Bob, definition.Build());
        var linked = Fixture(game, game.Alice, 0, 3);
        var other = Fixture(game, game.Alice, 0, 4);
        ((Permanent)game.Place(game.Bob, "Treacherous Link")).AttachTo(linked);
        if (poison > 0) game.Place(game.Bob, "Repercussion");
        game.Place(game.Bob, "Fynn, the Fangbearer");

        Assert.Equal(life, DamageEventCombatRisk.ForBlock(game.Alice, linked, attacker));
        if (poison > 0)
        {
            game.Alice.AddCounters(CounterType.Poison, Player.LethalPoisonCounters - poison - 1);
            Assert.False(DamageEventCombatRisk.BlockLoses(game.Alice, linked, attacker));
            game.Alice.AddCounters(CounterType.Poison, 1);
            Assert.True(DamageEventCombatRisk.BlockLoses(game.Alice, linked, attacker));
        }
        else
        {
            game.Alice.LifeTotal = life + 1;
            Assert.False(DamageEventCombatRisk.BlockLoses(game.Alice, linked, attacker));
            game.Alice.LifeTotal = life;
            Assert.True(DamageEventCombatRisk.BlockLoses(game.Alice, linked, attacker));
        }

        // Only the other creature's block saves its player (CR 704.5a, 704.5c).
        await Declare(game, game.Bob, (attacker, game.Alice));
        foreach (var shipped in new[] { false, true })
            Assert.Equal(other, Assert.Single((await Bot(game.Alice, shipped).DeclareBlockersAsync(
                game.Context(game.Alice), [attacker], [linked, other])).Blockers).Blocker);

        using var played = Seats(2);
        var hit = Put(played, played.Bob, definition.Build());
        var moved = Fixture(played, played.Alice, 0, 3);
        ((Permanent)played.Place(played.Bob, "Treacherous Link")).AttachTo(moved);
        played.Place(played.Bob, "Repercussion");
        played.Place(played.Bob, "Fynn, the Fangbearer");
        played.Script(played.Bob).QueueAttackers(new CombatPlan([new(hit, played.Alice)]));
        played.Script(played.Alice).QueueBlockers(new BlockPlan([new(moved, hit)]));
        await played.RunTurnAsync(played.Bob);
        Assert.Equal((20 - life, poison), (played.Alice.LifeTotal, played.Alice.PoisonCounters));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoBotAttacksIntoABlockWhoseMovedPoisonIsLethal(bool shipped)
    {
        using var game = Seats(2);
        var attacker = Fixture(game, game.Bob, 5, 5);
        ((Permanent)game.Place(game.Alice, "Treacherous Link")).AttachTo(attacker);
        var blocker = Fixture(game, game.Alice, 2, 2, "Infect");
        Assert.False(DamageEventCombatRisk.KeepsAttackerHome(game.Bob, attacker, [], [blocker], game.Alice));
        game.Bob.AddCounters(CounterType.Poison, Player.LethalPoisonCounters - 2);
        Assert.True(DamageEventCombatRisk.KeepsAttackerHome(game.Bob, attacker, [], [blocker], game.Alice));
        game.SetAgent(game.Bob, Bot(game.Bob, shipped));
        var attacks = game.Record<CreatureAttacksEvent>();
        await game.RunTurnAsync(game.Bob);
        Assert.Empty(attacks);
    }

    [Fact]
    public async Task RiteOfPassageCountersChangeTheLiveSecondStrike()
    {
        using var game = Seats(2);
        var attacker = Fixture(game, game.Bob, 2, 4, "Double strike");
        var blocker = Fixture(game, game.Alice, 1, 5, "First strike");
        game.Place(game.Bob, "Rite of Passage");
        var plan = new BlockPlan([new(blocker, attacker)]);
        var forecast = CombatExchangeForecast.Play(game.Alice, [attacker], plan);
        var hits = game.Record<CombatDamageDealtEvent>();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(plan);

        await game.RunTurnAsync(game.Bob);

        // CR 510.4 and 603.3. The counter resolves between damage steps. The forecast keeps
        // the original power, while the live second strike uses the increased power.
        Assert.Contains(new CombatExchangeForecast.Hit(attacker, blocker, 2, false), forecast.Hits);
        Assert.DoesNotContain(blocker, forecast.Departures);
        var secondStrike = Assert.Single(hits, hit => hit.SourceInstanceId == attacker.InstanceId && !hit.IsFirstStrike);
        Assert.Equal(3, secondStrike.Amount);
        Assert.False(blocker.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2, true, false, false)]
    [InlineData(4, false, true, false)]
    [InlineData(4, true, false, true)]
    public async Task TheWatchersSeeOnlyTheDamageThatArrived(int seats, bool doubled, bool prevented, bool doubleStrike)
    {
        using var game = Seats(seats);
        var bob = game.Bob;
        var alice = game.Alice;
        var striker = CardDefinition.Creature("Fixture Sliver", "", 3, 8).WithSubtype(CardSubtype.Sliver)
            .WithKeyword("Deathtouch").WithKeyword("Trample");
        if (doubleStrike) striker.WithKeyword("Double strike");
        var attacker = Put(game, bob, striker.Build());
        var blocker = Fixture(game, alice, 1, 5);
        blocker.MarkDamage(1);
        var names = new HashSet<string>(StringComparer.Ordinal)
            { "Fynn, the Fangbearer", "Synapse Sliver", "Repercussion", "Rite of Passage" };
        var watchers = CardRecords.All.Values.Where(record => names.Contains(record.Card)
            && record.Lines.Any(line => line.ProvedBy.Any(proof =>
                proof.StartsWith("family:triggered(watched-event;", StringComparison.Ordinal)))).ToArray();
        Assert.Equal(names.Count, watchers.Length);
        foreach (var watcher in watchers) Put(game, bob, DefinitionOf(watcher.Card)!);
        if (doubled)
        {
            game.Place(alice, "Gratuitous Violence");
            game.Place(bob, "Gratuitous Violence");
        }
        if (prevented) game.Services.Replacements.Register(new TurnDamageShield());

        var plan = new BlockPlan([new(blocker, attacker)]);
        var forecast = CombatExchangeForecast.Play(alice, [attacker], plan);
        var lifeCost = forecast.Hits.Sum(hit => WatchedDamageValue.AfterDamage(bob, hit.Source, hit.Recipient, hit.Amount).Life);
        var counters = forecast.Hits.Count(hit => hit.Recipient == attacker);
        var playerHits = forecast.Hits.Where(hit => hit.Recipient == alice).ToArray();
        var hitCost = playerHits.Select(hit => CombatHitBlockValue.For(alice, hit.Source, hit.Amount)).ToArray();
        var poison = hitCost.Sum(hit => hit.Poison);
        var drawn = hitCost.Sum(hit => hit.Points) / CreatureSacrificeActivationPolicy.PointsPerCard;
        var aliceDamage = playerHits.Sum(hit => hit.Amount)
            + forecast.Hits.Where(hit => hit.Recipient == blocker).Sum(hit => hit.Amount);
        var draws = game.Record<CardDrawnEvent>();
        var beforeCombat = 0;
        game.Script(bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            beforeCombat = draws.Count;
            return PriorityAction.Pass;
        });
        game.Script(bob).QueueYesNo(true);
        game.Script(bob).QueueYesNo(true);

        await Compare(game, attacker, alice, plan, "damage, counters, poison and draws from the arriving packets");
        Assert.Equal(20 - lifeCost, bob.LifeTotal);
        Assert.Equal(20 - aliceDamage, alice.LifeTotal);
        Assert.Equal(poison, alice.PoisonCounters);
        Assert.Equal(counters, attacker.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(drawn, draws.Skip(beforeCombat).Count(draw => draw.Player == bob));
        Assert.Equal(!prevented, !blocker.IsPresentOnBattlefield);
        Assert.Equal(prevented ? 0 : doubleStrike ? 4 : 2, poison);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsBlockThePoisonHitAtNineWithADamageWatcherOnTheTable(bool shipped, int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Bob, "Fynn, the Fangbearer");
        game.Place(game.Bob, "Repercussion");
        game.Alice.AddPoisonCounters(9);
        var attacker = Fixture(game, game.Bob, 1, 5, "Deathtouch");
        var blocker = Fixture(game, game.Alice, 0, 1);
        game.SetAgent(game.Alice, Bot(game.Alice, shipped));
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));

        await game.RunTurnAsync(game.Bob);

        Assert.False(game.Alice.HasLost);
        Assert.False(blocker.IsPresentOnBattlefield);
        Assert.Equal(9, game.Alice.PoisonCounters);
        Assert.Equal(19, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsTradeOnlyWhenTheBlockersDamageArrives(bool shipped, int seats)
    {
        foreach (var prevented in new[] { false, true })
        {
            using var game = Seats(seats);
            game.Place(game.Bob, "Death Pits of Rath");
            var attacker = Fixture(game, game.Bob, 5, 5);
            var blocker = Fixture(game, game.Alice, 1, 1);
            if (prevented) game.Services.Replacements.Register(new FiniteDamageShield(attacker, 1));
            game.SetAgent(game.Alice, Bot(game.Alice, shipped));
            game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
            var blocks = game.Record<CreatureBlocksEvent>();

            await game.RunTurnAsync(game.Bob);

            Assert.Equal(!prevented, blocks.Count > 0);
            Assert.Equal(prevented, attacker.IsPresentOnBattlefield);
            Assert.Equal(prevented, blocker.IsPresentOnBattlefield);
        }
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsAvoidDamageToTheirOwnEnchantedCreatureAndHoldDarkConfidant(bool shipped, int seats)
    {
        using var game = Seats(seats);
        var attacker = Fixture(game, game.Bob, 1, 5);
        ((Permanent)game.Place(game.Alice, "Binding Agony")).AttachTo(attacker);
        foreach (var opponent in game.Players.Where(player => player != game.Bob))
            Fixture(game, opponent, 2, 6);
        game.Bob.LoseLife(18);
        var confidant = game.Place(game.Bob, "Dark Confidant", ZoneType.Hand);
        game.Place(game.Bob, "Swamp");
        game.Place(game.Bob, "Swamp");
        game.SetAgent(game.Bob, Bot(game.Bob, shipped));
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Bob);

        Assert.Empty(attacks);
        Assert.Equal(ZoneType.Hand, confidant.Zone);
        Assert.Equal(2, game.Bob.LifeTotal);
    }

    /// <summary>CR 701.15b: it must attack a player other than the one who goaded it. One has a blocker whose damage would be
    /// lethal, the other has none.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsSendAGoadedAttackerWhereItsDamageTriggersCostLeast(bool shipped)
    {
        using var game = Seats(4);
        game.Place(game.Alice, "Repercussion");
        var attacker = Fixture(game, game.Bob, 1, 5);
        Fixture(game, game.Carol, 3, 4);
        using (game.Game.EnterScope()) Assert.True(game.Game.Goad(game.Alice, attacker));
        game.Bob.LoseLife(17);
        game.SetAgent(game.Bob, Bot(game.Bob, shipped));
        game.SetAgent(game.Carol, Bot(game.Carol, shipped));

        await game.RunTurnAsync(game.Bob);

        Assert.Equal(19, game.Players[3].LifeTotal);
        Assert.Equal(3, game.Bob.LifeTotal);
    }

    /// <summary>CR 508.1d: the goaded creature attacks whatever the bot would like, so its damage trigger counts first.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BothBotsCountAGoadedAttackerBeforeTheySendAnother(bool shipped, bool goaded)
    {
        using var game = Seats(2);
        var free = Fixture(game, game.Bob, 4, 9);
        var other = Fixture(game, game.Bob, 4, 9);
        foreach (var creature in new[] { free, other })
            ((Permanent)game.Place(game.Alice, "Backfire")).AttachTo(creature);
        if (goaded)
            using (game.Game.EnterScope()) Assert.True(game.Game.Goad(game.Alice, other));
        game.Bob.LoseLife(13);
        game.SetAgent(game.Bob, Bot(game.Bob, shipped));
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Bob);

        if (goaded) Assert.Same(other, Assert.Single(attacks).Attacker);
        Assert.False(game.Bob.HasLost);
    }

    /// <summary>CR 509.1b, 701.60c, 702.111b: one creature can't block a suspected attacker, so its damage never arrives.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TheEngineBotFearsTheBlockersOfASuspectedAttackerOnlyInPairs(int blockers)
    {
        using var game = Seats(2);
        game.Place(game.Alice, "Repercussion");
        var attacker = Fixture(game, game.Bob, 3, 9);
        for (var i = 0; i < blockers; i++) Fixture(game, game.Alice, 3, 9, "Defender");
        Assert.True(SuspectAction.Apply(attacker, attacker.Ref));
        game.Bob.LoseLife(17);
        game.SetAgent(game.Bob, new HeuristicBotAgent());

        await game.RunTurnAsync(game.Bob);

        Assert.Equal(blockers == 1 ? 17 : 20, game.Alice.LifeTotal);
        Assert.Equal(3, game.Bob.LifeTotal);
    }

    private static async Task<CombatExchangeForecast.Outcome> Compare(TestGame game, Permanent attacker, object side,
        BlockPlan plan, string description, Permanent? unblocked = null, Permanent? witness = null, bool priceBlocks = false)
    {
        Permanent[] attackers = unblocked is null ? [attacker] : [attacker, unblocked];
        var forecast = CombatExchangeForecast.Play(game.Alice, attackers, plan, side, priceBlocks: priceBlocks);
        if (plan.Blockers.Count == 1 && !CombatAbilities.HasFirstOrDoubleStrike(attacker) && !CombatAbilities.HasTrample(attacker))
        {
            var blocker = plan.Blockers[0].Blocker;
            var duel = BlockKeywordForecast.ForPair(attacker, blocker);
            if (!CombatAbilities.HasFirstOrDoubleStrike(blocker) && !duel.Blocker.FirstStrike
                && !duel.Attacker.FirstStrike && !duel.Attacker.Trample)
            {
                Assert.True(forecast.Hits.Where(hit => hit.Recipient == blocker).Sum(hit => hit.Amount) == duel.AttackDamage(attacker),
                    $"{description}: attacker packet");
                Assert.True(forecast.Hits.Where(hit => hit.Recipient == attacker).Sum(hit => hit.Amount) == duel.BlockDamage(blocker),
                    $"{description}: blocker packet");
            }
        }
        var hits = game.Record<CombatDamageDealtEvent>();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([.. attackers.Select(source => new AttackerDeclaration(source, side))]));
        game.Script(game.Alice).QueueBlockers(plan);
        await game.RunTurnAsync(game.Bob);
        var actual = hits.Select(hit => (hit.SourceInstanceId, hit.TargetInstanceId,
            hit.Amount, hit.IsFirstStrike)).ToArray();
        var expected = forecast.Hits.Select(hit => (hit.Source.InstanceId, hit.Recipient is Permanent card
            ? card.InstanceId : ((Player)hit.Recipient).Id, hit.Amount, hit.FirstStrike)).ToArray();
        Assert.True(expected.SequenceEqual(actual),
            $"{description}: expected {string.Join(", ", expected.Select(hit => (hit.Amount, hit.FirstStrike)))}, "
            + $"dealt {string.Join(", ", actual.Select(hit => (hit.Amount, hit.IsFirstStrike)))}");
        var permanents = plan.Blockers.Select(block => block.Blocker).Concat(attackers);
        if (side is Permanent permanent) permanents = permanents.Append(permanent);
        if (witness is not null) permanents = permanents.Append(witness);
        foreach (var creature in permanents)
            Assert.Equal(forecast.Departures.Contains(creature), !creature.IsPresentOnBattlefield);
        return forecast;
    }

    private static async Task<BlockPlan> Blocks(TestGame game, bool shipped, Permanent attacker, Permanent blocker)
    {
        await Declare(game, game.Bob, (attacker, game.Alice));
        return await Bot(game.Alice, shipped).DeclareBlockersAsync(game.Context(game.Alice), [attacker], [blocker]);
    }

    private static IPlayerAgent Bot(Player player, bool shipped) =>
        shipped ? BotSeat.Create(player, "Midrange", seed: 7563, strategy: "heuristic") : new HeuristicBotAgent();

    private static CardDefinition? DefinitionOf(string name) =>
        DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!).Card?.Definition;

    private static Permanent Put(TestGame game, Player owner, CardDefinition definition) =>
        (Permanent)game.Place(owner, DefinitionBuild.Build(definition, owner));

    private static Permanent Fixture(TestGame game, Player owner, int power, int toughness, string? keyword = null) =>
        new WatchedCreatureFixtures.Creature(power, toughness, Keyword: keyword).Place(game, owner);
}
