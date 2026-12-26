using System.Runtime.CompilerServices;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.SecondEffects.Games.TriggeredTargetSecondEffects;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class TriggeredTargetSecondEffects : ISecondEffectGames
{
    internal const string Treefolk = "Abominable Treefolk";
    internal const string Bear = "Grizzly Bears";
    internal const string Giant = "Hill Giant";
    internal const string Flicker = "Flicker of Fate";
    internal const string Mutavault = "Mutavault";
    internal const string Heliod = "Heliod, Sun-Crowned";
    internal const string Marshal = "Benalish Marshal";
    internal const string Lions = "Savannah Lions";
    internal const string Unsummon = "Unsummon";
    internal const string Mirror = "Mirage Mirror";
    internal const string Man = "Impossible Man";
    internal const string Ring = "Sol Ring";
    internal const string Butcher = "Faceless Butcher";
    internal const string Elemental = "Air-Cult Elemental";
    internal const string Shark = "Armaggon, Future Shark";
    internal const string Hoverbike = "High-Speed Hoverbike";
    internal const string Sweepers = "Hoverguard Sweepers";
    internal const string Repulsors = "Repulsor Bots";
    internal const string Vic = "Vic Fontaine, One Night Only";
    internal const string Divination = "Divination";
    internal const string Petradon = "Petradon";
    internal const string Island = "Island";

    private const string TreefolkCitation = "family:triggered(watched-event;When ~ enters^ tap target creature an opponent controls. That creature doesn't untap during its controller's next untap step.)";
    private const string ButcherCitation = "family:triggered(watched-event;When ~ enters^ exile another target creature.)";
    private const string ElementalCitation = "family:triggered(watched-event;Whirlwind — When ~ enters^ return up to one other target creature to its owner's hand.)";
    private const string SharkCitation = "family:triggered(watched-event;When ~ enters^ destroy up to three target creatures.)";
    private const string HoverbikeCitation = "family:triggered(watched-event;When ~ enters^ tap up to one target creature.)";
    private const string SweepersCitation = "family:triggered(watched-event;When ~ enters^ you may return up to two target creatures to their owners' hands.)";
    private const string RepulsorsCitation = "family:triggered(watched-event;When ~ enters^ return up to two other target artifacts and/or creatures to their owners' hands.)";
    private const string VicCitation = "family:triggered(watched-event;Seek out — Whenever you draw your second card each turn^ one or two target creatures each get +2/+0 and gain lifelink until end of turn.)";
    private const string PetradonCitation = "family:triggered(watched-event;When ~ enters^ exile two target lands.)";
    private const string TreefolkTarget = "ability[0].Targets[0]";
    private const string TreefolkType = TreefolkTarget + ".Filter.Filter.A";

    private static ObjectFilter Creature => ObjectFilter.Is(CardType.Creature);
    private static ObjectFilter OpposingCreature => Creature & ObjectFilter.AnOpponentControls;
    private static TargetSpec TreefolkSpec => new(Selector.Permanents(OpposingCreature), 1, 1, TargetRules.None)
    {
        Description = "target creature an opponent controls",
    };

    internal sealed record TargetVariant(string Card, string Mana, string Role, string Citation, int Min, int Max,
        bool Another, ZoneType Destination)
    {
        internal TargetSpec Spec => new(Selector.Permanents(Creature), Min, Max, new(NotItsSource: Another))
        {
            Description = Card switch
            {
                Butcher => "another target creature",
                Elemental => "up to one other target creature",
                Hoverbike => "up to one target creature",
                _ => "up to two target creatures",
            },
        };
    }

    internal static IReadOnlyList<TargetVariant> Variants { get; } =
    [
        new(Butcher, "2BB", "target/another", ButcherCitation, 1, 1, true, ZoneType.Exile),
        new(Elemental, "4UU", "target/another/up to one", ElementalCitation, 0, 1, true, ZoneType.Hand),
        new(Hoverbike, "2", "target/up to one", HoverbikeCitation, 0, 1, false, ZoneType.Battlefield),
        new(Sweepers, "6UU", "target/up to several", SweepersCitation, 0, 2, false, ZoneType.Hand),
    ];

    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("target", "zone identity", ReadTime.Resolve, Treefolk, TreefolkCitation, TreefolkTarget, TreefolkSpec,
            nameof(TriggeredTargetGames.TheReturnedCreatureIsANewObject), [Bear, Flicker]),
        Game("target/HasCardType", "Types", ReadTime.Offer, Treefolk, TreefolkCitation, TreefolkType, OpposingCreature,
            nameof(TriggeredTargetGames.TheOfferUsesCurrentTypes), [Mutavault, Heliod, Bear]),
        Game("target/HasCardType", "Types", ReadTime.Resolve, Treefolk, TreefolkCitation, TreefolkType, OpposingCreature,
            nameof(TriggeredTargetGames.LosingTheTypeInResponseSavesTheSameObject), [Heliod, Marshal, Lions, Unsummon]),
        Game("target/HasCardType", "copy", ReadTime.Offer, Treefolk, TreefolkCitation, TreefolkType, OpposingCreature,
            nameof(TriggeredTargetGames.TheOfferUsesTheCopyUntilItExpires), [Mirror, Bear]),
        Game("target/HasCardType", "copy", ReadTime.Resolve, Treefolk, TreefolkCitation, TreefolkType, OpposingCreature,
            nameof(TriggeredTargetGames.TheTargetCanCopyItsWayOutOfTheInstruction), [Man, Ring]),
        Game("target/another", "zone identity", ReadTime.Resolve, Butcher, ButcherCitation, TreefolkTarget,
            Variants[0].Spec,
            nameof(TriggeredTargetGames.AnotherTargetCannotBeTheSourceOrItsOwnReturn), [Bear, Flicker, Giant]),
        Game("target/another/up to one", "zone identity", ReadTime.Resolve, Elemental, ElementalCitation, TreefolkTarget,
            Variants[1].Spec,
            nameof(TriggeredTargetGames.ZeroTargetsIsAChoiceButABlinkedTargetIsGone), [Bear, Flicker]),
        Game("target/up to several", "zone identity", ReadTime.Resolve, Shark, SharkCitation, TreefolkTarget,
            new TargetSpec(Selector.Permanents(Creature), 0, 3, TargetRules.None) { Description = "up to three target creatures" },
            nameof(TriggeredTargetGames.TheOptionalGroupRechecksEachTarget), [Bear, Giant, Flicker]),
        Game("target/required group", "zone identity", ReadTime.Resolve, Petradon, PetradonCitation, TreefolkTarget,
            new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Land)), 2, 2, TargetRules.None) { Description = "two target lands" },
            nameof(TriggeredTargetGames.TheRequiredGroupStillExilesTheLegalLand), [Mutavault, Island, Flicker]),
        Game("target/up to one", "zone identity", ReadTime.Resolve, Hoverbike, HoverbikeCitation, TreefolkTarget,
            Variants[2].Spec, nameof(TriggeredTargetGames.AChosenCreatureCanBlinkPastAnOptionalTap), [Bear, Flicker]),
        Game("target/another/up to several", "zone identity", ReadTime.Resolve, Repulsors, RepulsorsCitation, TreefolkTarget,
            new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Artifact) | Creature), 0, 2, new(NotItsSource: true))
                { Description = "up to two other target artifacts and/or creatures" },
            nameof(TriggeredTargetGames.TheOtherGroupKeepsItsUnblinkedTarget), [Bear, Giant, Ring, Flicker]),
        Game("target/one or several", "zone identity", ReadTime.Resolve, Vic, VicCitation, TreefolkTarget,
            new TargetSpec(Selector.Permanents(Creature), 1, 2, TargetRules.None) { Description = "one or two target creatures" },
            nameof(TriggeredTargetGames.TheOneOrTwoGroupKeepsItsUnblinkedTarget), [Bear, Giant, Divination, Flicker]),
        .. Variants.SelectMany(CharacteristicGames),
    ];

    private static SecondEffectGame Game(string role, string property, ReadTime time, string card, string citation,
        string slot, object node, string method, string[] helpers) =>
        new(new("triggered", role, property, time), card, citation, slot, node, typeof(TriggeredTargetGames), method, [2], helpers);

    private static IEnumerable<SecondEffectGame> CharacteristicGames(TargetVariant variant)
    {
        foreach (var property in new[] { "Types", "copy" })
        {
            var offer = Game(variant.Role + "/HasCardType", property, ReadTime.Offer, variant.Card, variant.Citation,
                TreefolkTarget + ".Filter.Filter", Creature, nameof(TriggeredTargetGames.TheOfferReadsBothChanges),
                [Mutavault, Mirror, Bear]);
            yield return offer with { Row = [variant.Card, 2] };

            var resolution = Game(variant.Role + "/HasCardType", property, ReadTime.Resolve, variant.Card, variant.Citation,
                TreefolkTarget + ".Filter.Filter", Creature, nameof(TriggeredTargetGames.EachChangedTargetIsRechecked),
                [Heliod, Marshal, Lions, Unsummon, Man, Ring]);
            yield return resolution with { Row = [variant.Card, 2] };
        }
    }
}

[Trait("Category", "Guard")]
[OwnCardRows("One witness for each targeting shape with different choice and resolution rules")]
public sealed class TriggeredTargetGames
{
    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task TheReturnedCreatureIsANewObject(int seats)
    {
        using var game = Table(seats);
        var opponent = game.Players.Last();
        var bear = Put(game, opponent, Bear);
        var before = bear.Ref;

        await EnterAndChoose(game, Treefolk, "2GU", bear);
        await ScenarioKit.Cast(game, opponent, Flicker, "1W", bear);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.NotEqual(before, bear.Ref); // CR 400.7
        Assert.False(bear.IsTapped); // CR 608.2b, the only target left
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task TheOfferUsesCurrentTypes(int seats)
    {
        using var game = Table(seats);
        var opponent = game.Players.Last();
        var land = Put(game, opponent, Mutavault);
        var god = Put(game, opponent, Heliod);
        var bear = Put(game, opponent, Bear);
        Assert.False(CurrentCharacteristics.HasType(land, CardType.Creature));
        Assert.False(CurrentCharacteristics.HasType(god, CardType.Creature)); // CR 700.5
        await Activate(game, opponent, land, "1");
        await game.ResolveAsync();
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Creature)); // CR 613.1d

        await EnterAndChoose(game, Treefolk, "2GU", land);
        AssertOffer(game, 1, 1, land, bear); // CR 601.2c, 603.3d
        await game.ResolveAsync();
        Assert.True(land.IsTapped);
        Assert.False(bear.IsTapped);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task LosingTheTypeInResponseSavesTheSameObject(int seats)
    {
        using var game = Table(seats);
        var opponent = game.Players.Last();
        var god = Put(game, opponent, Heliod);
        Put(game, opponent, Marshal);
        var lion = Put(game, opponent, Lions);
        Assert.True(CurrentCharacteristics.HasType(god, CardType.Creature));
        var before = god.Ref;

        await EnterAndChoose(game, Treefolk, "2GU", god);
        await ScenarioKit.Cast(game, opponent, Unsummon, "U", lion);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, lion.Zone);
        Assert.Equal(before, god.Ref);
        Assert.False(CurrentCharacteristics.HasType(god, CardType.Creature)); // CR 700.5
        Assert.False(god.IsTapped); // CR 608.2b
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task TheOfferUsesTheCopyUntilItExpires(int seats)
    {
        using var game = Table(seats);
        var opponent = game.Players.Last();
        var mirror = Put(game, opponent, Mirror);
        var bear = Put(game, opponent, Bear);
        var before = mirror.Ref;
        Assert.False(CurrentCharacteristics.HasType(mirror, CardType.Creature));
        await Activate(game, opponent, mirror, "2", bear);
        await game.ResolveAsync();
        Assert.True(CurrentCharacteristics.HasType(mirror, CardType.Creature)); // CR 707.2

        await EnterAndChoose(game, Treefolk, "2GU", mirror);
        AssertOffer(game, 1, 1, mirror, bear);
        await game.ResolveAsync();
        Assert.True(mirror.IsTapped); // The copied type also qualifies at resolution.

        await game.RunTurnAsync(game.Alice);
        Assert.Equal(before, mirror.Ref);
        Assert.False(CurrentCharacteristics.HasType(mirror, CardType.Creature)); // CR 514.2
        game.SetTurn(game.Alice);
        await EnterAndChoose(game, Treefolk, "2GU", bear);
        AssertOffer(game, 1, 1, bear);
        await game.ResolveAsync();
        Assert.True(bear.IsTapped);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task TheTargetCanCopyItsWayOutOfTheInstruction(int seats)
    {
        using var game = Table(seats);
        var opponent = game.Players.Last();
        var man = Put(game, opponent, Man);
        var ring = Put(game, opponent, Ring);
        var before = man.Ref;

        await EnterAndChoose(game, Treefolk, "2GU", man);
        await Activate(game, opponent, man, "2U", ring);
        await game.ResolveAsync();

        Assert.Equal(before, man.Ref);
        Assert.True(CurrentCharacteristics.HasType(man, CardType.Artifact));
        Assert.False(CurrentCharacteristics.HasType(man, CardType.Creature));
        Assert.False(man.IsTapped); // CR 608.2b, 707.2
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task AnotherTargetCannotBeTheSourceOrItsOwnReturn(int seats)
    {
        using var game = Table(seats);
        var opponent = game.Players.Last();
        var bear = Put(game, opponent, Bear);
        var giant = Put(game, game.Alice, Giant);
        var before = bear.Ref;

        var butcher = await EnterAndChoose(game, Butcher, "2BB", bear);
        AssertOffer(game, 1, 1, bear, giant);
        await ScenarioKit.Cast(game, opponent, Flicker, "1W", bear);
        await game.ResolveAsync();

        Assert.NotEqual(before, bear.Ref);
        Assert.All(new[] { bear, butcher, giant }, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task ZeroTargetsIsAChoiceButABlinkedTargetIsGone(int seats)
    {
        using var game = Table(seats);
        var opponent = game.Players.Last();
        var bear = Put(game, opponent, Bear);
        var before = bear.Ref;

        var first = await EnterAndChoose(game, Elemental, "4UU");
        AssertOffer(game, 0, 1, bear);
        await game.ResolveAsync();
        Assert.Equal(before, bear.Ref);

        await EnterAndChoose(game, Elemental, "4UU", bear);
        AssertOffer(game, 0, 1, bear, first);
        await ScenarioKit.Cast(game, opponent, Flicker, "1W", bear);
        await game.ResolveAsync();

        Assert.NotEqual(before, bear.Ref);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.Equal(ZoneType.Battlefield, first.Zone);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task TheOptionalGroupRechecksEachTarget(int seats)
    {
        using var game = Table(seats);
        var opponent = game.Players.Last();
        var bear = Put(game, opponent, Bear);
        var giant = Put(game, game.Alice, Giant);
        var bearBefore = bear.Ref;
        var giantBefore = giant.Ref;

        var first = await EnterAndChoose(game, Shark, "6BB", bear, giant);
        AssertOffer(game, 0, 3, bear, giant, first);
        await ScenarioKit.Cast(game, opponent, Flicker, "1W", bear);
        await ScenarioKit.Cast(game, game.Alice, Flicker, "1W", giant);
        await game.ResolveAsync();
        Assert.NotEqual(bearBefore, bear.Ref);
        Assert.NotEqual(giantBefore, giant.Ref);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.Equal(ZoneType.Battlefield, giant.Zone); // All chosen targets illegal.

        var bearReturned = bear.Ref;
        await EnterAndChoose(game, Shark, "6BB", bear, giant);
        await ScenarioKit.Cast(game, opponent, Flicker, "1W", bear);
        await game.ResolveAsync();
        Assert.NotEqual(bearReturned, bear.Ref);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.Equal(ZoneType.Graveyard, giant.Zone); // One chosen target still legal.
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task TheRequiredGroupStillExilesTheLegalLand(int seats)
    {
        using var game = Table(seats);
        var opponent = game.Players.Last();
        var vault = Put(game, opponent, Mutavault);
        var island = Put(game, game.Alice, Island);
        await Activate(game, opponent, vault, "1");
        await game.ResolveAsync();
        var before = vault.Ref;

        await EnterAndChoose(game, Petradon, "6RR", vault, island);
        AssertOffer(game, 2, 2, vault, island);
        await ScenarioKit.Cast(game, opponent, Flicker, "1W", vault);
        await game.ResolveAsync();

        Assert.NotEqual(before, vault.Ref); // CR 400.7
        Assert.Equal(ZoneType.Battlefield, vault.Zone); // CR 608.2b, a land again as a new object
        Assert.Equal(ZoneType.Exile, island.Zone);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task AChosenCreatureCanBlinkPastAnOptionalTap(int seats)
    {
        using var game = Table(seats);
        var opponent = game.Players.Last();
        var bear = Put(game, opponent, Bear);
        var before = bear.Ref;

        await EnterAndChoose(game, Hoverbike, "2", bear);
        AssertOffer(game, 0, 1, bear);
        await ScenarioKit.Cast(game, opponent, Flicker, "1W", bear);
        await game.ResolveAsync();

        Assert.NotEqual(before, bear.Ref);
        Assert.False(bear.IsTapped);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task TheOtherGroupKeepsItsUnblinkedTarget(int seats)
    {
        using var game = Table(seats);
        var opponent = game.Players.Last();
        var bear = Put(game, opponent, Bear);
        var giant = Put(game, game.Alice, Giant);
        var ring = Put(game, game.Alice, Ring);

        await EnterAndChoose(game, Repulsors, "4UU", bear, giant);
        AssertOffer(game, 0, 2, bear, giant, ring);
        await ScenarioKit.Cast(game, opponent, Flicker, "1W", bear);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.Equal(ZoneType.Hand, giant.Zone);
        Assert.Equal(ZoneType.Battlefield, ring.Zone);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task TheOneOrTwoGroupKeepsItsUnblinkedTarget(int seats)
    {
        using var game = Table(seats);
        var opponent = game.Players.Last();
        var bear = Put(game, opponent, Bear);
        var giant = Put(game, game.Alice, Giant);
        var vic = await ScenarioKit.Cast(game, game.Alice, Vic, "1RW");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, game.Alice, Divination, "2U");
        await ResolveTop(game, game.Alice);
        await ChooseTriggerTargets(game, bear, giant);
        AssertOffer(game, 1, 2, bear, giant, (Permanent)vic);
        await ScenarioKit.Cast(game, opponent, Flicker, "1W", bear);
        await game.ResolveAsync();

        Assert.Equal(2, bear.GetEffectivePower());
        Assert.Equal(5, giant.GetEffectivePower());
    }

    [Theory, SecondEffectCase]
    [InlineData(Butcher, 2), InlineData(Butcher, 4)]
    [InlineData(Elemental, 2), InlineData(Elemental, 4)]
    [InlineData(Hoverbike, 2), InlineData(Hoverbike, 4)]
    [InlineData(Sweepers, 2), InlineData(Sweepers, 4)]
    public async Task TheOfferReadsBothChanges(string card, int seats)
    {
        using var game = Table(seats, card);
        var variant = Variants.Single(variant => variant.Card == card);
        var opponent = game.Players.Last();
        var bear = Put(game, opponent, Bear);
        var land = Put(game, opponent, Mutavault);
        var mirror = Put(game, opponent, Mirror);
        await Activate(game, opponent, land, "1");
        await game.ResolveAsync();
        await Activate(game, opponent, mirror, "2", bear);
        await game.ResolveAsync();

        var source = await EnterAndChoose(game, card, variant.Mana, land);
        Assert.Equal((variant.Min, variant.Max), Counts(game));
        var offer = game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates;
        Assert.Contains(land, offer); // CR 613.1d
        Assert.Contains(mirror, offer); // CR 707.2
        Assert.Contains(bear, offer);
        Assert.Equal(card == Sweepers, offer.Contains(source)); // CR 115.1d
        if (card == Sweepers) game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal(variant.Destination, land.Zone);
        Assert.Equal(card == Hoverbike, land.IsTapped);
    }

    [Theory, SecondEffectCase]
    [InlineData(Butcher, 2), InlineData(Butcher, 4)]
    [InlineData(Elemental, 2), InlineData(Elemental, 4)]
    [InlineData(Hoverbike, 2), InlineData(Hoverbike, 4)]
    [InlineData(Sweepers, 2), InlineData(Sweepers, 4)]
    public async Task EachChangedTargetIsRechecked(string card, int seats)
    {
        using var game = Table(seats, card);
        var variant = Variants.Single(variant => variant.Card == card);
        var opponent = game.Players.Last();
        var god = Put(game, opponent, Heliod);
        Put(game, opponent, Marshal);
        var lion = Put(game, opponent, Lions);
        var man = Put(game, opponent, Man);
        var ring = Put(game, opponent, Ring);
        var godBefore = god.Ref;
        var manBefore = man.Ref;

        // CR 608.2b: Sweepers has no resolution choice once its sole target becomes illegal.
        await EnterAndChoose(game, card, variant.Mana, god);
        await ScenarioKit.Cast(game, opponent, Unsummon, "U", lion);
        await game.ResolveAsync();
        Assert.Equal(godBefore, god.Ref);
        Assert.False(god.IsTapped);

        await EnterAndChoose(game, card, variant.Mana, man);
        await Activate(game, opponent, man, "2U", ring);
        await game.ResolveAsync();
        Assert.Equal(manBefore, man.Ref);
        Assert.False(man.IsTapped);
    }

    private static TestGame Table(int seats, string? card = null, [CallerMemberName] string method = "")
    {
        var evidence = SecondEffectEvidence.Declared.First(game => game.Class == typeof(TriggeredTargetGames)
            && game.Method == method && (card is null || game.Card == card));
        Assert.Empty(CardPlayability.RefusedIn([evidence.Card, .. evidence.Helpers], EmbeddedCardRepository.Shared, seats));
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(seat, seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null, playersGame: true);
    }

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static async Task<Permanent> EnterAndChoose(TestGame game, string name, string mana, params Permanent[] picks)
    {
        var source = (Permanent)await ScenarioKit.Cast(game, game.Alice, name, mana);
        await ResolveTop(game, game.Alice);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        await ChooseTriggerTargets(game, picks);
        return source;
    }

    private static async Task ChooseTriggerTargets(TestGame game, params Permanent[] picks)
    {
        game.Script(game.Alice).QueueTargets(picks);
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context(game.Alice));
        var firing = Assert.IsAssignableFrom<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Equal(picks.Cast<object>(), firing.ChosenTargets.SelectMany(targets => targets));
    }

    private static async Task Activate(TestGame game, Player player, Permanent permanent, string mana, params object[] targets)
    {
        game.AddMana(player, mana);
        var ability = Assert.Single(permanent.Abilities.OfType<IActivatedAbility>(), a => a is not IManaAbility);
        Assert.True(await game.ActivateAsync(player, ability, targets));
    }

    private static async Task ResolveTop(TestGame game, Player player) =>
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(player));

    private static void AssertOffer(TestGame game, int min, int max, params Permanent[] expected)
    {
        Assert.Equal((min, max), Counts(game));
        Assert.Equal(expected.Cast<object>().ToHashSet(), game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.ToHashSet());
    }

    private static (int Min, int Max) Counts(TestGame game)
    {
        var request = game.Script(game.Alice).TargetRequestsSeen[^1];
        return (request.MinTargets, request.MaxTargets);
    }
}
