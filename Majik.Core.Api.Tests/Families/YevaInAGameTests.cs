using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class YevaInAGameTests
{
    internal const string Yeva = "Yeva, Nature's Herald";
    private const string Family = "line." + FlashPermissionFamily.FamilyName;
    private const string Bear = "Grizzly Bears";
    private const string Text = "You may cast green creature spells as though they had flash.";
    private static readonly FlashPermissionFamily Reader = new();

    [Theory]
    [InlineData(Yeva)]
    public async Task ThePrintedGrantLetsItsControllerCastAnOrdinaryGreenCreatureOnAnOpponentsTurn(string name)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var bear = game.Place(you, Bear, ZoneType.Hand);
        game.SetTurn(game.Bob, StepStateType.Upkeep, turn: 2);
        game.AddMana(you, "1G");
        KeywordLines.Offer(game, you).CastableCardIds.Should().NotContain(bear.InstanceId);
        (await game.CastAsync(you, bear)).Should().BeFalse();
        game.Place(you, name);
        KeywordLines.Offer(game, you).CastableCardIds.Should().Contain(bear.InstanceId);
        (await game.CastAsync(you, bear)).Should().BeTrue();
        you.ManaPool.Total.Should().Be(0);
        bear.Abilities.OfType<KeywordAbility>().Should().NotContain(ability => ability.Keyword == "Flash");
        await game.ResolveAsync();
        bear.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADeckBuiltYevaCastsWithItsOwnFlashAndStartsGrantingOnlyOnTheBattlefield(int seats)
    {
        const string commander = "Ghalta, Primal Hunger";
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Yeva], repository, seats).Should().BeEmpty();
        DeckCheck.Problems([new(commander, 1, IsCommander: true), new(Yeva, 1), new(Bear, 1), new("Forest", 97)],
            [], GameFormat.Commander, repository, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: [Yeva, Bear, .. Enumerable.Repeat("Forest", 97)], Commanders: [commander]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Alice;
        game.SetTurn(game.Players[^1], StepStateType.Upkeep, turn: seats);
        var yeva = FromLibrary(Yeva);
        var bear = FromLibrary(Bear);
        game.AddMana(you, "2GG");
        Offered(game, you, bear).Should().BeFalse();
        (await game.CastAsync(you, yeva)).Should().BeTrue();
        you.ManaPool.IsEmpty.Should().BeTrue();
        game.AddMana(you, "1G");
        Offered(game, you, bear).Should().BeFalse();
        await game.ResolveAsync();
        Offered(game, you, bear).Should().BeTrue();
        (await game.CastAsync(you, bear)).Should().BeTrue();
        you.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();
        bear.Zone.Should().Be(ZoneType.Battlefield);

        ICard FromLibrary(string name)
        {
            var card = you.Zones.Library.GetCards().Single(card => card.Name == name);
            game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Hand);
            return card;
        }
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = FlashPermissionFamily.CombinedPartition)]
    public async Task OnlyTheSourcesControllerGetsTimingForGreenCreatureSpells()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var you = game.Carol;
        var green = game.Place(you, "Watchwolf", ZoneType.Hand);
        var nongreen = game.Place(you, "Hill Giant", ZoneType.Hand);
        var noncreature = game.Place(you, "Rampant Growth", ZoneType.Hand);
        var opponents = game.Place(game.Alice, Bear, ZoneType.Hand);
        var playerTurn = game.Bob;
        game.SetTurn(playerTurn, StepStateType.Upkeep, turn: 2);
        game.Place(you, Yeva);
        game.AddMana(you, "3GWGR");
        game.AddMana(game.Alice, "1G");

        Offered(game, you, green).Should().BeTrue();
        Offered(game, you, nongreen).Should().BeFalse();
        Offered(game, you, noncreature).Should().BeFalse();
        Offered(game, game.Alice, opponents).Should().BeFalse();
        (await game.CastAsync(you, nongreen)).Should().BeFalse();
        (await game.CastAsync(you, noncreature)).Should().BeFalse();
        (await game.CastAsync(game.Alice, opponents)).Should().BeFalse();
        (await game.CastAsync(you, green)).Should().BeTrue();
        await game.ResolveAsync();
        green.Zone.Should().Be(ZoneType.Battlefield);
        game.SetTurn(you);
        Offered(game, you, nongreen).Should().BeTrue("normal main phase timing still permits ordinary creatures");
        Offered(game, you, noncreature).Should().BeTrue("normal main phase timing still permits sorceries");
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = FlashPermissionFamily.CombinedPartition)]
    public async Task StolenYevaReadsTheActualCasterAndLeavesZonePermissionToTheCastPipeline()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var yeva = (Permanent)game.Place(game.Alice, Yeva);
        var exiled = (Card)game.Place(game.Bob, Bear, ZoneType.Exile);
        var ownersCard = (Card)game.Place(game.Alice, Bear, ZoneType.Exile);
        var noPermission = game.Place(game.Bob, Bear, ZoneType.Graveyard);
        game.SetTurn(game.Bob, StepStateType.Upkeep, turn: 2);
        game.AddMana(game.Carol, "1G");
        game.AddMana(game.Alice, "1G");
        exiled.GrantRuntimeExileCast(game.Carol, PermittedCastPrice.ItsManaCost);
        ownersCard.GrantRuntimeExileCast(game.Alice, PermittedCastPrice.ItsManaCost);
        Offered(game, game.Alice, ownersCard).Should().BeTrue();
        Offered(game, game.Carol, exiled).Should().BeFalse();
        (await CastFromExile(game, game.Carol, exiled)).Should().BeFalse();

        game.Services.Effects.Register(ControlEffects.Gain(yeva, game.Carol));
        Offered(game, game.Alice, ownersCard).Should().BeFalse();
        Offered(game, game.Carol, exiled).Should().BeTrue("the permitted caster controls Yeva");
        Offered(game, game.Carol, noPermission).Should().BeFalse();
        (await game.CastAsync(game.Carol, noPermission)).Should().BeFalse();
        (await CastFromExile(game, game.Alice, ownersCard)).Should().BeFalse();
        (await CastFromExile(game, game.Carol, exiled)).Should().BeTrue();
        game.Carol.ManaPool.IsEmpty.Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(2);
        await game.ResolveAsync();
        exiled.Controller.Should().BeSameAs(game.Carol);
        exiled.Owner.Should().BeSameAs(game.Bob);
    }

    [Fact]
    public async Task LosingTheAbilityAndLeavingTheBattlefieldEachWithdrawThePermission()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var yeva = (Permanent)game.Place(you, Yeva);
        var bear = game.Place(you, Bear, ZoneType.Hand);
        game.SetTurn(game.Bob, StepStateType.Upkeep, turn: 2);
        game.AddMana(you, "1G");
        Offered(game, you, bear).Should().BeTrue();

        var loss = AbilityEffects.LoseAll(yeva);
        game.Services.Effects.Register(loss);
        Offered(game, you, bear).Should().BeFalse();
        (await game.CastAsync(you, bear)).Should().BeFalse();
        game.Services.Effects.Unregister(loss);
        Offered(game, you, bear).Should().BeTrue();

        var incarnation = yeva.Ref;
        yeva.MarkFaceDown();
        Offered(game, you, bear).Should().BeFalse();
        yeva.TurnFaceUp();
        yeva.Ref.Should().Be(incarnation);
        Offered(game, you, bear).Should().BeTrue();

        game.Leave(yeva, ZoneType.Exile);
        Offered(game, you, bear).Should().BeFalse();
        (await game.CastAsync(you, bear)).Should().BeFalse();
        game.Services.Zones.MoveCard(yeva, ZoneType.Exile, ZoneType.Battlefield, you);
        yeva.Ref.Should().NotBe(incarnation);
        Offered(game, you, bear).Should().BeTrue();
        (await game.CastAsync(you, bear)).Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyWithoutThePrintedGrantWithdrawsTimingUntilItEnds(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var yeva = (Permanent)game.Place(you, Yeva);
        var reference = (Permanent)game.Place(game.Bob, Bear);
        var spell = game.Place(you, Bear, ZoneType.Hand);
        game.SetTurn(game.Players[^1], StepStateType.Upkeep, turn: 2);
        game.AddMana(you, "1G");
        Offered(game, you, spell).Should().BeTrue();

        var effects = game.Services.Effects;
        var copy = CopyEffects.RegisterCopy(effects, yeva, reference);
        effects.SyncAbilityGrants();
        (yeva.GetEffectivePower(), yeva.GetEffectiveToughness()).Should().Be((2, 2));
        Offered(game, you, spell).Should().BeFalse();
        (await game.CastAsync(you, spell)).Should().BeFalse();
        spell.Zone.Should().Be(ZoneType.Hand);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        you.ManaPool.Total.Should().Be(2);

        effects.Unregister(copy);
        effects.SyncAbilityGrants();
        Offered(game, you, spell).Should().BeTrue();
        (await game.CastAsync(you, spell)).Should().BeTrue();
        you.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();
        spell.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task TimingUsesTheCreatureSpellsProposedFaceAndStillRequiresPayment()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Yeva);
        var you = game.Alice;
        var printed = CardDefinition.Creature("Fixture Morpher", "{1}{G}", 2, 2)
            .WithAbility(new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{1}{G}"))).Build();
        var card = game.Place(you, DefinitionBuild.Build(printed, you), ZoneType.Hand);
        game.SetTurn(you);
        var asMorph = CastOptions.Candidates(you, game.Context(you))
            .Single(option => ReferenceEquals(option.Card, card) && option.Alternative is FaceDownCastCost);
        game.SetTurn(game.Bob, StepStateType.Upkeep, turn: 2);
        game.AddMana(you, "1GR");
        (await game.ActAsync(you, new PriorityAction.CastSpell(card, [], AlternativeCost: asMorph.Alternative)))
            .Should().BeFalse("the proposed face-down spell is a colorless creature");
        you.ManaPool.Total.Should().Be(3);
        (await game.CastAsync(you, card)).Should().BeTrue("the face-up spell is green");
        you.ManaPool.Total.Should().Be(1);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);

        var bear = game.Place(you, Bear, ZoneType.Hand);
        game.AddMana(you, "1");
        Offered(game, you, bear).Should().BeFalse("two mana without green cannot pay the cost");
        (await game.CastAsync(you, bear)).Should().BeFalse();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = FlashPermissionFamily.CombinedPartition)]
    public async Task ATokenCopyGrantsToItsOwnControllerAfterTheOriginalLeaves()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var original = (Permanent)game.Place(game.Alice, Yeva);
        var copy = TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones).Single();
        var first = game.Place(game.Alice, Bear, ZoneType.Hand);
        var throughCopy = game.Place(game.Carol, Bear, ZoneType.Hand);
        game.SetTurn(game.Bob, StepStateType.Upkeep, turn: 2);
        game.AddMana(game.Alice, "1G");
        game.AddMana(game.Carol, "1G");

        Offered(game, game.Alice, first).Should().BeTrue();
        Offered(game, game.Carol, throughCopy).Should().BeTrue();
        game.Leave(original, ZoneType.Graveyard);
        Offered(game, game.Alice, first).Should().BeFalse();
        (await game.CastAsync(game.Carol, throughCopy)).Should().BeTrue();
        await game.ResolveAsync();
        throughCopy.Zone.Should().Be(ZoneType.Battlefield);
        game.Leave(copy, ZoneType.Exile);
        var second = game.Place(game.Carol, Bear, ZoneType.Hand);
        game.AddMana(game.Carol, "1G");
        Offered(game, game.Carol, second).Should().BeFalse();
    }

    [Theory]
    [InlineData("You may cast green spells as though they had flash.")]
    [InlineData("You may cast green creature spells from your hand as though they had flash.")]
    [InlineData("You may cast green creature spells as though they had flash during your turn.")]
    [InlineData("Each player may cast green creature spells as though they had flash.")]
    public void NearbyPermissionsKeepTheirOwnUnprovedWording(string line)
    {
        var row = new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = line };
        Reader.Read(row, line).Should().BeNull();
        DefinitionGenerator.Generate(row).Card.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheReaderAndWriterUseTheOneOwnedOccurrence(bool ownFirst)
    {
        var quoted = $"Equipped creature has “Flying\n{Text}”";
        var row = new CardEntity
        {
            Name = "Fixture",
            TypeLine = "Creature",
            OracleText = ownFirst ? $"{Text}\n{quoted}" : $"{quoted}\n{Text}",
        };
        Reader.Read(row, Text).Should().BeNull();
        var owned = PrintedLines.Of(row).Where(line => Reader.Read(row, line) is not null).Should().ContainSingle().Which;
        owned.Number.Should().Be(ownFirst ? 1 : 3);
        var reading = Reader.Read(row, owned)!;
        Reader.TryRender(reading).Should().Be(Text);
        Reader.Uncite(Reader.Cite(reading), row).Should().BeNull();
        Reader.Uncite(Reader.Cite(reading), row, owned).Should().Be(reading);
        var definition = Reader.Define(reading)!.Value.Should().ContainSingle().Which;
        ((IAbilitySourceWriter)Reader).TryWriteAbility(definition, row.Name).Should().NotBeNull();
    }

    internal static bool Offered(TestGame game, Player caster, ICard card) =>
        KeywordLines.Offer(game, caster).CastableCardIds.Contains(card.InstanceId);

    private static Task<bool> CastFromExile(TestGame game, Player caster, Card card) =>
        game.ActAsync(caster, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new ExileCastAlternativeCost("Yeva proof", card.RuntimeExileCastCost!)));
}
