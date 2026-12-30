using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 711.2, 702.87. Crossing a level boundary updates the size and the power granted by that symbol.</summary>
[Trait("NotAGuard", "plays the listed cards through the facade")]
public sealed class LevelerAbilitiesInAGameTests
{
    private enum ActionKind { None, Damage, Loot, Draw, Shrink, Pump, Tokens, Regenerate }

    private sealed record Band(int Min, int Max, int Power, int Toughness, string[] Keywords,
        ActionKind Action = ActionKind.None, int Amount = 0, string Mana = "", bool Tap = false,
        int Anthem = 0, bool MerfolkOnly = false, bool BlackBlockers = false);

    private sealed record Printed(string Name, string Cast, string LevelUp, int Power, int Toughness, Band Lower, Band Upper);

    private static readonly Printed[] CardsWithBands =
    [
        new("Brimstone Mage", "2R", "3R", 2, 2,
            new(1, 2, 2, 3, [], ActionKind.Damage, 1, Tap: true), new(3, int.MaxValue, 2, 4, [], ActionKind.Damage, 3, Tap: true)),
        new("Coralhelm Commander", "UU", "1", 2, 2,
            new(2, 3, 3, 3, ["Flying"]), new(4, int.MaxValue, 4, 4, ["Flying"], Anthem: 1, MerfolkOnly: true)),
        new("Enclave Cryptologist", "U", "1U", 0, 1,
            new(1, 2, 0, 1, [], ActionKind.Loot, Tap: true), new(3, int.MaxValue, 0, 1, [], ActionKind.Draw, Tap: true)),
        new("Guul Draz Assassin", "B", "1B", 1, 1,
            new(2, 3, 2, 2, [], ActionKind.Shrink, 2, "B", Tap: true),
            new(4, int.MaxValue, 4, 4, [], ActionKind.Shrink, 4, "B", Tap: true)),
        new("Kabira Vindicator", "3W", "2W", 2, 4,
            new(2, 4, 3, 6, [], Anthem: 1), new(5, int.MaxValue, 4, 8, [], Anthem: 2)),
        new("Kargan Dragonlord", "RR", "R", 2, 2,
            new(4, 7, 4, 4, ["Flying"]), new(8, int.MaxValue, 8, 8, ["Flying", "Trample"], ActionKind.Pump, 1, "R")),
        new("Kazandu Tuskcaller", "1G", "1G", 1, 1,
            new(2, 5, 1, 1, [], ActionKind.Tokens, 1, Tap: true), new(6, int.MaxValue, 1, 1, [], ActionKind.Tokens, 2, Tap: true)),
        new("Null Champion", "1B", "3", 1, 1,
            new(1, 3, 4, 2, []), new(4, int.MaxValue, 7, 3, [], ActionKind.Regenerate, Mana: "B")),
        new("Zulaport Enforcer", "B", "4", 1, 1,
            new(1, 2, 3, 3, []), new(3, int.MaxValue, 5, 5, [], BlackBlockers: true)),
    ];

    public static TheoryData<string, int> Cards()
    {
        var rows = new TheoryData<string, int>();
        foreach (var card in CardFilter.Current.OfOrFirst(CardsWithBands, card => card.Name))
        {
            rows.Add(card.Name, 2);
            rows.Add(card.Name, 4);
        }
        return rows;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [Validates("Brimstone Mage", 1)]
    [Validates("Brimstone Mage", 2)]
    [Validates("Brimstone Mage", 3)]
    [Validates("Brimstone Mage", 4)]
    [Validates("Brimstone Mage", 5)]
    [Validates("Brimstone Mage", 6)]
    [Validates("Brimstone Mage", 7)]
    [Validates("Coralhelm Commander", 1)]
    [Validates("Coralhelm Commander", 2)]
    [Validates("Coralhelm Commander", 3)]
    [Validates("Coralhelm Commander", 4)]
    [Validates("Coralhelm Commander", 5)]
    [Validates("Coralhelm Commander", 6)]
    [Validates("Coralhelm Commander", 7)]
    [Validates("Coralhelm Commander", 8)]
    [Validates("Enclave Cryptologist", 1)]
    [Validates("Enclave Cryptologist", 2)]
    [Validates("Enclave Cryptologist", 3)]
    [Validates("Enclave Cryptologist", 4)]
    [Validates("Enclave Cryptologist", 5)]
    [Validates("Enclave Cryptologist", 6)]
    [Validates("Enclave Cryptologist", 7)]
    [Validates("Guul Draz Assassin", 1)]
    [Validates("Guul Draz Assassin", 2)]
    [Validates("Guul Draz Assassin", 3)]
    [Validates("Guul Draz Assassin", 4)]
    [Validates("Guul Draz Assassin", 5)]
    [Validates("Guul Draz Assassin", 6)]
    [Validates("Guul Draz Assassin", 7)]
    [Validates("Kabira Vindicator", 1)]
    [Validates("Kabira Vindicator", 2)]
    [Validates("Kabira Vindicator", 3)]
    [Validates("Kabira Vindicator", 4)]
    [Validates("Kabira Vindicator", 5)]
    [Validates("Kabira Vindicator", 6)]
    [Validates("Kabira Vindicator", 7)]
    [Validates("Kargan Dragonlord", 1)]
    [Validates("Kargan Dragonlord", 2)]
    [Validates("Kargan Dragonlord", 3)]
    [Validates("Kargan Dragonlord", 4)]
    [Validates("Kargan Dragonlord", 5)]
    [Validates("Kargan Dragonlord", 6)]
    [Validates("Kargan Dragonlord", 7)]
    [Validates("Kargan Dragonlord", 8)]
    [Validates("Kazandu Tuskcaller", 1)]
    [Validates("Kazandu Tuskcaller", 2)]
    [Validates("Kazandu Tuskcaller", 3)]
    [Validates("Kazandu Tuskcaller", 4)]
    [Validates("Kazandu Tuskcaller", 5)]
    [Validates("Kazandu Tuskcaller", 6)]
    [Validates("Kazandu Tuskcaller", 7)]
    [Validates("Null Champion", 1)]
    [Validates("Null Champion", 2)]
    [Validates("Null Champion", 3)]
    [Validates("Null Champion", 4)]
    [Validates("Null Champion", 5)]
    [Validates("Null Champion", 6)]
    [Validates("Zulaport Enforcer", 1)]
    [Validates("Zulaport Enforcer", 2)]
    [Validates("Zulaport Enforcer", 3)]
    [Validates("Zulaport Enforcer", 4)]
    [Validates("Zulaport Enforcer", 5)]
    [Validates("Zulaport Enforcer", 6)]
    public async Task EachBandChangesAtItsBoundariesAndGivesItsAbilitiesBack(string name, int seats)
    {
        var printed = CardsWithBands.Single(card => card.Name == name);
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, name, ZoneType.Hand);
        var merfolk = (Permanent)game.Place(you, "Merfolk of the Pearl Trident");
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        var green = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        var black = (Permanent)game.Place(game.Bob, "Black Knight");
        for (var i = 0; i < 10; i++) game.Place(you, "Island", ZoneType.Library);
        game.Place(you, "Island", ZoneType.Hand);
        game.AddMana(you, printed.Cast);
        Assert.True(await game.CastAsync(you, source));
        await game.ResolveAsync();
        source.ClearSummoningSickness();
        var levelUp = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        Assert.True(levelUp.IsSorcerySpeed);
        game.AddMana(you, printed.LevelUp);
        Assert.True(await game.ActivateAsync(you, levelUp));
        await game.ResolveAsync();
        Assert.Equal(1, source.Counters.Count(CounterType.Level));
        Assert.Equal(0, you.ManaPool.Total);

        var (lower, upper) = (printed.Lower, printed.Upper);
        foreach (var level in new[] { 0, lower.Min - 1, lower.Min, lower.Max, upper.Min, upper.Min + 1, lower.Max })
        {
            SetLevel(level);
            var band = level >= upper.Min ? upper : level >= lower.Min && level <= lower.Max
                ? lower : new Band(0, 0, printed.Power, printed.Toughness, []);
            Assert.Equal((band.Power, band.Toughness), (source.GetEffectivePower(), source.GetEffectiveToughness()));
            await Check(band);
        }

        SetLevel(upper.Min);
        var lose = AbilityEffects.LoseAll(source);
        game.Services.Effects.Register(lose);
        game.Services.Effects.SyncAbilityGrants();
        Assert.DoesNotContain(source.Abilities.OfType<ActivatedAbility>(), ability => !ReferenceEquals(ability, levelUp));
        Assert.All(upper.Keywords, keyword => Assert.False(source.HasEffectiveKeyword(keyword)));
        Assert.Equal(1, merfolk.GetEffectivePower());
        Assert.Equal(2, bear.GetEffectivePower());
        Assert.True(BlockLegality.CanBlock(green, source, game.Services.Effects));
        game.Services.Effects.Unregister(lose);
        game.Services.Effects.SyncAbilityGrants();
        await Check(upper);

        void SetLevel(int level)
        {
            var change = level - source.Counters.Count(CounterType.Level);
            if (change > 0) source.Counters.Add(CounterType.Level, change);
            if (change < 0) source.Counters.Remove(CounterType.Level, -change);
            game.Services.Effects.SyncAbilityGrants();
        }

        async Task Check(Band band)
        {
            Assert.Equal(band.Keywords.Contains("Flying"), source.HasEffectiveKeyword("Flying"));
            Assert.Equal(band.Keywords.Contains("Trample"), source.HasEffectiveKeyword("Trample"));
            Assert.Equal(1 + band.Anthem, merfolk.GetEffectivePower());
            Assert.Equal(1 + band.Anthem, merfolk.GetEffectiveToughness());
            var bearsBonus = band.MerfolkOnly ? 0 : band.Anthem;
            Assert.Equal((2 + bearsBonus, 2 + bearsBonus), (bear.GetEffectivePower(), bear.GetEffectiveToughness()));
            Assert.Equal(6, green.GetEffectivePower());
            Assert.Equal(!band.BlackBlockers && !band.Keywords.Contains("Flying"),
                BlockLegality.CanBlock(green, source, game.Services.Effects));
            if (band.BlackBlockers) Assert.True(BlockLegality.CanBlock(black, source, game.Services.Effects));

            var grants = source.Abilities.OfType<ActivatedAbility>().Where(ability => !ReferenceEquals(ability, levelUp));
            if (band.Action == ActionKind.None)
            {
                Assert.Empty(grants);
                return;
            }
            var ability = Assert.Single(grants);
            var life = game.Bob.LifeTotal;
            var (hand, library, graveyard) = (you.Zones.Hand.Count, you.Zones.Library.Count, you.Zones.Graveyard.Count);
            var elephants = Elephants().ToArray();
            if (source.IsTapped) source.Untap();
            if (band.Mana.Length > 0) game.AddMana(you, band.Mana);
            object? target = band.Action == ActionKind.Damage ? game.Bob : band.Action == ActionKind.Shrink ? green : null;
            if (target is not null) game.Script(you).QueueTargets([target]);
            Assert.True(await game.ActivateAsync(you, ability));
            Assert.Equal(band.Tap, source.IsTapped);
            Assert.Equal(0, you.ManaPool.Total);
            await game.ResolveAsync();
            switch (band.Action)
            {
                case ActionKind.Damage:
                    Assert.Equal(life - band.Amount, game.Bob.LifeTotal);
                    break;
                case ActionKind.Loot:
                case ActionKind.Draw:
                    var loot = band.Action == ActionKind.Loot;
                    Assert.Equal(hand + (loot ? 0 : 1), you.Zones.Hand.Count);
                    Assert.Equal(library - 1, you.Zones.Library.Count);
                    Assert.Equal(graveyard + (loot ? 1 : 0), you.Zones.Graveyard.Count);
                    break;
                case ActionKind.Shrink:
                    Assert.Equal((6 - band.Amount, 6 - band.Amount), (green.GetEffectivePower(), green.GetEffectiveToughness()));
                    break;
                case ActionKind.Pump:
                    Assert.Equal((band.Power + band.Amount, band.Toughness), (source.GetEffectivePower(), source.GetEffectiveToughness()));
                    break;
                case ActionKind.Tokens:
                    var newTokens = Elephants().Except(elephants).ToArray();
                    Assert.Equal(band.Amount, newTokens.Length);
                    Assert.All(newTokens, token =>
                    {
                        Assert.Equal((3, 3), (token.GetEffectivePower(), token.GetEffectiveToughness()));
                        Assert.Equal(ManaColor.Green, Assert.Single(token.GetEffectiveColors()));
                    });
                    break;
                case ActionKind.Regenerate:
                    Assert.Equal(1, source.RegenerationShieldCount);
                    RegenerateSelfLineProof.Destroy(game, game.Bob, source);
                    await game.ResolveAsync();
                    Assert.Equal(0, source.RegenerationShieldCount);
                    Assert.True(source.IsPresentOnBattlefield);
                    Assert.True(source.IsTapped);
                    break;
            }
            game.Services.Effects.ExpireEndOfTurn();
        }

        IEnumerable<Permanent> Elephants() => you.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.IsToken && card.HasSubtype(CardSubtype.Elephant));
    }

    // CR 707.2, 613.4b-c: a copy has no level counters, and a later size-setting effect replaces the band's size.
    [Theory]
    [MemberData(nameof(Cards))]
    public async Task ACopyStartsWithoutLevelsAndALaterSizeReplacesTheBand(string name, int seats)
    {
        var printed = CardsWithBands.Single(card => card.Name == name);
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, name);
        original.Counters.Add(CounterType.Level, printed.Upper.Min);
        game.Services.Effects.SyncAbilityGrants();
        var copy = await BuildContextAurasInAGameTests.CopyToken(game, original);
        Assert.Equal(0, copy.Counters.Count(CounterType.Level));
        Assert.Equal((printed.Power, printed.Toughness), (copy.GetEffectivePower(), copy.GetEffectiveToughness()));
        Assert.Single(copy.Abilities.OfType<ActivatedAbility>());

        game.Services.Effects.Register(PtEffects.AnimatedBasePt(original, 1, 1));
        Assert.Equal((1, 1), (original.GetEffectivePower(), original.GetEffectiveToughness()));
        original.Counters.Add(CounterType.PlusOnePlusOne);
        Assert.Equal((2, 2), (original.GetEffectivePower(), original.GetEffectiveToughness()));
    }

    // CR 113.7a, 711.4: an ability on the stack stays when the level symbol that gave it no longer applies.
    [Fact]
    public async Task LosingTheLevelsDoesNotStopAnAbilityThatIsAlreadyWaiting()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Brimstone Mage");
        source.ClearSummoningSickness();
        source.Counters.Add(CounterType.Level, 3);
        game.Services.Effects.SyncAbilityGrants();
        Assert.True(await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Last(), game.Bob));
        source.Counters.Remove(CounterType.Level, 3);
        game.Services.Effects.SyncAbilityGrants();
        await game.ResolveAsync();
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        Assert.Equal((2, 2), (source.GetEffectivePower(), source.GetEffectiveToughness()));
    }
}
