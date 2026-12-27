using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.BotReplay;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Spells;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(LibraryTopLookFamily.FamilyName, LibraryTopCreatureHasteFamily.FamilyName)]
public sealed partial class ThundermaneInAGameTests
{
    private const string Dragon = "Thundermane Dragon";
    private const string Creature = "Rumbling Baloth";
    private const string Look = "line." + LibraryTopLookFamily.FamilyName;
    private const string Haste = "line." + LibraryTopCreatureHasteFamily.FamilyName;
    private const string WithHaste = "normal-library-haste";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => card.Name == Dragon || StandingZonePlayFamilyGames.Selects(card)
        || StandingZonePlayFamilyGames.SelectsRevealOnly(card);
    public static WholeCards.IPlaysLine LineGame => WholeCards.CardLineGame.OfCard(PlayLibraryTop);

    private static Task PlayLibraryTop(string name)
    {
        if (name == Dragon) return new ThundermaneInAGameTests().ItsControllerCastsTheFourPowerCreatureWithHasteInAStrictGame(2);
        if (EmbeddedCardRepository.Shared.GetByName(name) is { } card && StandingZonePlayFamilyGames.SelectsRevealOnly(card))
            return StandingZonePlayFamilyGames.PlayPublicReveal(name);
        return StandingZonePlaysInAGameTests.PlayPrintedPermissions(name);
    }

    [Theory]
    [InlineData("power 4", "power 3")]
    [InlineData("this way", "from anywhere")]
    [InlineData("until end of turn", "permanently")]
    public void AChangedInstructionGetsNoCreditForTheOriginalPermission(string printed, string changed)
    {
        var family = new LibraryTopCreatureHasteFamily();
        var card = EmbeddedCardRepository.Shared.GetByName(Dragon)!;
        var line = PrintedLines.Of(card).Single(line => line.RecordText.Contains("power 4", StringComparison.Ordinal));
        var mutation = line.RecordText.Replace(printed, changed, StringComparison.Ordinal);
        var host = new CardEntity { Name = "Permission Source", TypeLine = "Creature — Dragon", OracleText = mutation };
        family.Read(card, line).Should().NotBeNull();
        family.Read(host, mutation).Should().BeNull();
    }

    [Theory]
    [InlineData("This creature has \"{0}\"")]
    [InlineData("Station\n4+ | {0}")]
    public void ConditionalOrGrantedTextIsNeverReadAsAStandingPermission(string wrapper)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Dragon)!;
        WholeLineFamily[] families = [new LibraryTopLookFamily(), new LibraryTopCreatureHasteFamily()];
        foreach (var family in families)
        {
            var line = PrintedLines.Of(card).Single(line => family.Read(card, line) is not null);
            var text = string.Format(System.Globalization.CultureInfo.InvariantCulture, wrapper, line.RecordText);
            var host = new CardEntity { Name = "Permission Source", TypeLine = "Artifact Creature", OracleText = text };
            family.Read(host, line.RecordText).Should().BeNull();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(Look, Scenario.Baseline)]
    [ProvesFamily(Haste, Scenario.Baseline)]
    public async Task ItsControllerCastsTheFourPowerCreatureWithHasteInAStrictGame(int seats)
    {
        CardPlayability.RefusedIn([Dragon], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Commanders: ["Lathliss, Dragon Queen"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        var source = (Permanent)game.Place(you, Dragon, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "3R");
        (await game.CastAsync(you, source)).Should().BeTrue();
        await game.ResolveAsync();
        source.HasEffectiveKeyword("Flying").Should().BeTrue();

        var top = (Permanent)game.Place(you, Creature, ZoneType.Library);
        var unknown = game.Place(you, "Forest", ZoneType.Library);
        SeatCardView.Of(you, top).MayKnowFace.Should().BeTrue();
        SeatCardView.Of(you, unknown).MayKnowFace.Should().BeFalse();
        foreach (var opponent in game.Players.Where(player => player != you))
            SeatCardView.Of(opponent, top).MayKnowFace.Should().BeFalse();

        game.AddMana(you, "2GG");
        Offers(game, you, top).Select(offer => offer.Id).Should().Equal(WithHaste);
        (await game.ActAsync(you, new PriorityAction.CastSpell(top, []) { LibraryHaste = true })).Should().BeTrue();
        top.HasEffectiveKeyword("Haste").Should().BeTrue();
        await game.ResolveAsync();
        BlockLegality.CanAttack(top, out _).Should().BeTrue();
        await game.RunTurnAsync(you);
        top.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OrdinaryAndHastyTopCastOffersAuthorizeOnlyTheirOwnWay(bool haste)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Dragon);
        game.Place(you, "Glarb, Calamity's Augur");
        var top = (Permanent)game.Place(you, Creature, ZoneType.Library);
        game.AddMana(you, "2GG");
        Offers(game, you, top).Select(offer => (offer.Id, offer.LibraryHaste))
            .Should().Equal(("normal", false), (WithHaste, true));
        var action = new PriorityAction.CastSpell(top, []) { LibraryHaste = haste };
        var saved = BotDecisionCodec.EncodePriority(action);
        var replayed = BotDecisionCodec.DecodePriority(saved, game.Context(), you)
            .Should().BeOfType<PriorityAction.CastSpell>().Which;
        replayed.LibraryHaste.Should().Be(haste);
        (await game.ActAsync(you, replayed)).Should().BeTrue();
        await game.ResolveAsync();
        top.HasEffectiveKeyword("Haste").Should().Be(haste);
    }

    [Fact]
    public async Task PayingTheCitadelsLifePriceDoesNotGrantHaste()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Dragon);
        game.Place(you, "Bolas's Citadel");
        var top = (Permanent)game.Place(you, Creature, ZoneType.Library);
        var lifePrice = Offers(game, you, top).Should().ContainSingle().Which;
        lifePrice.Id.Should().Be(PlayPermissions.TopInsteadWayId);
        (await game.ActAsync(you, new PriorityAction.CastSpell(top, [], AlternativeCost: lifePrice.Alternative)
        { LibraryHaste = true })).Should().BeFalse();
        (await game.ActAsync(you, new PriorityAction.CastSpell(top, [], AlternativeCost: lifePrice.Alternative)
        { LibraryHaste = lifePrice.LibraryHaste })).Should().BeTrue();
        await game.ResolveAsync();
        you.LifeTotal.Should().Be(16);
        top.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Fact]
    public async Task AnExplicitHastyWayDoesNotAuthorizeCastingFromHand()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Dragon);
        var creature = (Permanent)game.Place(game.Alice, Creature, ZoneType.Hand);
        game.AddMana(game.Alice, "2GG");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(creature, []) { LibraryHaste = true }))
            .Should().BeFalse();
        creature.Zone.Should().Be(ZoneType.Hand);
        creature.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Theory]
    [InlineData("Grizzly Bears", false)]
    [InlineData("Lightning Bolt", false)]
    [InlineData("Mountain", false)]
    [InlineData("Bonecrusher Giant", true)]
    public void TheOfferedFaceMustBeAQualifiedCreatureSpell(string name, bool shouldOffer)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Dragon);
        var top = game.Place(you, name, ZoneType.Library);
        game.AddMana(you, "8R");
        var offers = Offers(game, you, top);
        if (shouldOffer) offers.Select(offer => offer.Id).Should().Equal(WithHaste);
        else offers.Should().BeEmpty();
        LibraryTopPlayPermissions.PlayableLandFromTop(you).Should().BeNull();
        SeatCardView.Of(you, top).MayKnowFace.Should().BeTrue();
    }

    [Fact]
    [ProvesFamily(Look, Scenario.ControlChange)]
    [ProvesFamily(Haste, Scenario.ControlChange)]
    [ProvesFamily(Look, Scenario.ThreeSeats)]
    [ProvesFamily(Haste, Scenario.ThreeSeats)]
    public async Task AStolenDragonPermitsOnlyItsNewControllersLibrary()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Bob, Dragon);
        var former = game.Place(game.Bob, Creature, ZoneType.Library);
        var top = (Permanent)game.Place(game.Carol, Creature, ZoneType.Library);
        source.ChangeController(game.Carol);
        SeatCardView.Of(game.Bob, former).MayKnowFace.Should().BeFalse();
        SeatCardView.Of(game.Carol, top).MayKnowFace.Should().BeTrue();
        SeatCardView.Of(game.Alice, top).MayKnowFace.Should().BeFalse();
        SeatCardView.Of(game.Bob, top).MayKnowFace.Should().BeFalse();
        LibraryTopPlayPermissions.MayCastTopCard(game.Bob, former).Should().BeFalse();
        game.SetTurn(game.Carol);
        game.AddMana(game.Carol, "2GG");
        (await game.ActAsync(game.Carol, new PriorityAction.CastSpell(top, []) { LibraryHaste = true })).Should().BeTrue();
        await game.ResolveAsync();
        top.HasEffectiveKeyword("Haste").Should().BeTrue();
    }

    [Fact]
    [ProvesFamily(Look, Scenario.Copy)]
    [ProvesFamily(Haste, Scenario.Copy)]
    public async Task ACopyOfTheDragonGrantsThePermissionButTheCopiedSpellDoesNotGainHaste()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Bob, Dragon);
        var copy = (Permanent)game.Place(game.Alice, "Mind Stone");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, source);
        var top = (Permanent)game.Place(game.Alice, Creature, ZoneType.Library);
        SeatCardView.Of(game.Alice, top).MayKnowFace.Should().BeTrue();
        game.AddMana(game.Alice, "2GG");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(top, []) { LibraryHaste = true })).Should().BeTrue();
        var original = (Spell)game.Services.Stack.Top!;
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, game.Bob);
        var spellCopy = (Spell)game.Services.Stack.Top!;
        StateSnapshotter.SnapshotStackObjectCore(original, game.Bob).Card!.Keywords.Should().Contain("Haste");
        StateSnapshotter.SnapshotStackObjectCore(spellCopy, game.Bob).Card!.Keywords.Should().NotContain("Haste");
        await game.ResolveAsync();
        top.HasEffectiveKeyword("Haste").Should().BeTrue();
        var laterCopy = TokenFactory.CreateCopies(top, game.Bob, zones: game.Services.Zones).Single();
        laterCopy.HasEffectiveKeyword("Haste").Should().BeFalse();
        var next = game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Leave(copy, ZoneType.Exile);
        SeatCardView.Of(game.Alice, next).MayKnowFace.Should().BeFalse();

        var opposingTop = game.Place(game.Bob, Creature, ZoneType.Library);
        SeatCardView.Of(game.Bob, opposingTop).MayKnowFace.Should().BeTrue();
        var stone = (Permanent)game.Place(game.Bob, "Mind Stone");
        CopyEffects.RegisterCopy(game.Services.Effects, source, stone);
        SeatCardView.Of(game.Bob, opposingTop).MayKnowFace.Should().BeFalse();
        LibraryTopPlayPermissions.MayCastTopCard(game.Bob, opposingTop).Should().BeFalse();
    }

    [Fact]
    [ProvesFamily(Look, Scenario.LastKnownInformation)]
    [ProvesFamily(Haste, Scenario.LastKnownInformation)]
    public async Task TheHasteIsPresentAtCastPublicationAndContinuesAfterTheSourceLeaves()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Dragon);
        var top = (Permanent)game.Place(game.Alice, Creature, ZoneType.Library);
        var next = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        bool? atCast = null;
        game.Services.EventBus.Subscribe<SpellCastEvent>(cast =>
        {
            if (cast.Spell.Card == top) atCast = top.HasEffectiveKeyword("Haste");
        });
        game.AddMana(game.Alice, "2GG");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(top, []) { LibraryHaste = true })).Should().BeTrue();
        atCast.Should().BeTrue();
        game.Leave(source, ZoneType.Exile);
        SeatCardView.Of(game.Alice, next).MayKnowFace.Should().BeFalse();
        await game.ResolveAsync();
        top.HasEffectiveKeyword("Haste").Should().BeTrue();
    }

    [Fact]
    [ProvesFamily(Look, Scenario.Replacement)]
    [ProvesFamily(Haste, Scenario.Replacement)]
    public async Task ARedirectedResolutionUsesTheNextTopCardAndLeavesNoHasteOnTheExiledObject()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Dragon);
        var top = (Permanent)game.Place(game.Alice, Creature, ZoneType.Library);
        var next = game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == top && move.FromZone == ZoneType.Stack && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { ToZone = ZoneType.Exile }));
        game.AddMana(game.Alice, "2GG");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(top, []) { LibraryHaste = true })).Should().BeTrue();
        await game.ResolveAsync();
        top.Zone.Should().Be(ZoneType.Exile);
        top.HasEffectiveKeyword("Haste").Should().BeFalse();
        SeatCardView.Of(game.Alice, next).MayKnowFace.Should().BeTrue();
        SeatCardView.Of(game.Bob, next).MayKnowFace.Should().BeFalse();
    }

    private static CastOption[] Offers(TestGame game, Player player, ICard card)
    {
        var context = game.Context();
        var dry = new OfferDryRun(context, game.Services.Effects, player);
        return CastOptions.Candidates(player, context).Where(option => ReferenceEquals(option.Card, card)
            && dry.WhyNotCast(card, option.Alternative, option.Additional,
                backFace: option.BackFace == true, libraryHaste: option.LibraryHaste) is null).ToArray();
    }
}
