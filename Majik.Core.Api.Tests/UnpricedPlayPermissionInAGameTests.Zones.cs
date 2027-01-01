using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed partial class UnpricedPlayPermissionInAGameTests
{
    [Theory]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Library)]
    public async Task StandingSpellPermissionsOfferThePrintedAlternativeCosts(ZoneType zone)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, zone == ZoneType.Graveyard ? "Festival of Embers" : "Glarb, Calamity's Augur");
        var fireblast = game.Place(game.Alice, "Fireblast", zone);
        var snuffOut = game.Place(game.Alice, "Snuff Out", zone);
        var bear = game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Swamp");
        var mountains = new[] { game.Place(game.Alice, "Mountain"), game.Place(game.Alice, "Mountain") };

        game.Script(game.Alice).QueueTargets([game.Bob]);
        await TakeOffer(game, fireblast, c => c.AlternativeCost is PrintedAlternativeCost);
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(16);
        mountains.Should().OnlyContain(c => c.Zone == (zone == ZoneType.Graveyard ? ZoneType.Exile : ZoneType.Graveyard));

        game.Script(game.Alice).QueueTargets([bear]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(snuffOut, [],
            AlternativeCost: PrintedCastCosts.Alternative(snuffOut)))).Should().BeTrue();
        await game.ResolveAsync();
        bear.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(zone == ZoneType.Graveyard ? 14 : 16);
    }

    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Library)]
    public async Task SnapbackCanExileABlueCardFromHand(ZoneType zone)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var pitch = game.Place(game.Alice, "Opt", ZoneType.Hand);
        // Festival adds its life payment on top of Snapback's own alternative cost.
        if (zone == ZoneType.Graveyard) game.Place(game.Alice, "Festival of Embers");
        var spell = await Permit(game, "Snapback", zone, stampGraveyard: false);

        var option = PriorityLegalActions.Build(game.Context(game.Alice)).CastOptions!
            .Single(o => o.CardInstanceId == spell.InstanceId && o.Label.Contains("exile a blue card"));
        option.Kind.Should().Be(PermissionKind(zone, "Alternative"));
        option.Zone.Should().Be(zone.ToString());
        option.Label.Should().Contain("exile a blue card");
        option.ManaCost.Should().Be("{0}");
        game.Script(game.Alice).QueueTargets([bear]);
        await TakeOffer(game, spell, c => c.AlternativeCost is PrintedAlternativeCost);
        await game.ResolveAsync();

        pitch.Zone.Should().Be(ZoneType.Exile);
        bear.Zone.Should().Be(ZoneType.Hand);
        game.Alice.LifeTotal.Should().Be(zone == ZoneType.Graveyard ? 19 : 20);
    }

    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Library)]
    public async Task EvokeUsesThePrintedPriceAndStillSacrificesTheCreature(ZoneType zone)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        if (zone == ZoneType.Library)
        {
            game.Place(game.Alice, "Augur of Autumn");
            game.Place(game.Alice, "Memnite");
            game.Place(game.Alice, "Hill Giant");
        }
        var spell = await Permit(game, "Mulldrifter", zone, registerLibrary: false);
        var inHand = game.Place(game.Alice, "Mulldrifter", ZoneType.Hand);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Alice, "Island", ZoneType.Library);
        game.AddMana(game.Alice, "2U");

        var offers = PriorityLegalActions.Build(game.Context(game.Alice)).CastOptions!;
        var option = offers.Single(o => o.CardInstanceId == spell.InstanceId && o.Label.StartsWith("Evoke"));
        option.Kind.Should().Be("Evoke");
        option.Zone.Should().Be(zone.ToString());
        option.ManaCost.Should().Be("{2}{U}");
        option.Label.Should().StartWith("Evoke Mulldrifter for {2}{U} from ");
        offers.Should().ContainSingle(o => o.CardInstanceId == inHand.InstanceId && o.Kind == "Evoke" && o.Zone == "Hand");
        await TakeOffer(game, spell, c => c.AlternativeCost is PrintedAlternativeCost { Spec.Keyword: AlternativePriceKeyword.Evoke });
        await game.ResolveAsync();
        await game.ResolveAsync();
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        inHand.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(3, "the uncast copy and the two drawn cards");
    }

    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Library)]
    public async Task SpectacleRequiresAnOpponentToHaveLostLifeAndKeepsSorceryTiming(ZoneType zone)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var skewer = await Permit(game, "Skewer the Critics", zone);
        game.AddMana(game.Alice, "1RR");

        bool Offered() => OfferedPriorityActions.For(game.Context(game.Alice)).OfType<PriorityAction.CastSpell>()
            .Any(c => c.Card == skewer && c.AlternativeCost is SpectacleAlternativeCost);
        Offered().Should().BeFalse();
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        (await game.CastAsync(game.Alice, bolt)).Should().BeTrue();
        await game.ResolveAsync();
        Offered().Should().BeTrue();

        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        Offered().Should().BeFalse();
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await TakeOffer(game, skewer, c => c.AlternativeCost is SpectacleAlternativeCost);
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(14);
    }

    [Theory]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Library)]
    public async Task StandingLandPermissionPlaysTheBackFaceAndUsesTheLandDrop(ZoneType zone)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, zone == ZoneType.Library ? "Oracle of Mul Daya" : "Crucible of Worlds");
        var mdfc = game.Place(game.Alice, "Akoum Warrior", zone);
        // Oracle grants two land plays. Spend one to leave the same position for both sources.
        if (zone == ZoneType.Library)
        {
            var used = game.Place(game.Alice, "Island", ZoneType.Hand);
            (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(used))).Should().BeTrue();
        }

        PriorityKinds.Build(game.Context(game.Alice)).Should().Contain(typeof(CastSpellCommand),
            "the back land face keeps priority open even when there are no spells to cast");
        await TakeOffer(game, mdfc, c => c.MdfcBackFace == true);
        game.Alice.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == "Akoum Teeth");
        var forest = game.Place(game.Alice, "Forest", ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(forest))).Should().BeFalse();
    }

    [Fact]
    public async Task ABackLandIsRefusedWithACastOnlyPermissionOrANewExileObject()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var mdfc = game.Place(game.Alice, "Akoum Warrior", ZoneType.Exile);
        mdfc.GrantRuntimeExileCast(game.Alice, PermittedCastPrice.ItsManaCost);
        var back = new PriorityAction.CastSpell(mdfc, [], MdfcBackFace: true);
        var front = new PriorityAction.CastSpell(mdfc, [], MdfcBackFace: false);
        game.AddMana(game.Alice, "5R");

        OfferedPriorityActions.For(game.Context(game.Alice)).OfType<PriorityAction.CastSpell>()
            .Should().Contain(c => c.Card == mdfc && c.MdfcBackFace == false)
            .And.NotContain(c => c.Card == mdfc && c.MdfcBackFace == true);
        (await game.ActAsync(game.Alice, back)).Should().BeFalse();
        ExilePlayPermission.Grant(mdfc, game.Alice, PermittedCastPrice.ItsManaCost);
        game.Services.Zones.MoveCard(mdfc, ZoneType.Exile, ZoneType.Graveyard);
        game.Services.Zones.MoveCard(mdfc, ZoneType.Graveyard, ZoneType.Exile);

        (await game.ActAsync(game.Alice, back)).Should().BeFalse();
        (await game.ActAsync(game.Alice, front)).Should().BeFalse();
    }

    // CR 118.14, 609.4b — mana of any type pays the colorless symbol too, at the card's own cost.
    [Theory]
    [InlineData("Matter Reshaper", "RRR")]
    [InlineData("Hill Giant", "GGGG")]
    public async Task ManaOfAnyTypePaysForACardInAnOpponentsGraveyard(string name, string mana)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var card = game.Place(game.Bob, name, ZoneType.Graveyard);
        card.GrantRuntimeGraveyardNonOwnerCast(game.Alice, anyTypeMana: true);

        game.AddMana(game.Alice, mana[1..]);
        OfferedPriorityActions.For(game.Context(game.Alice)).Should().NotContain(a => a is PriorityAction.CastSpell);
        game.AddMana(game.Alice, mana[..1]);
        await TakeOffer(game, card, _ => true);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        card.Controller.Should().BeSameAs(game.Alice);
        card.Owner.Should().BeSameAs(game.Bob);
    }

    // CR 118.8, 119.4 — the permission's life and the alternative cost's life are one payment to afford.
    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public async Task TheLifeOfThePermissionAndOfTheAlternativeCostAddUp(int life, bool payable)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Festival of Embers");
        game.Place(game.Alice, "Swamp");
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Snuff Out", ZoneType.Graveyard);
        using (game.Game.EnterScope()) game.Alice.LoseLife(20 - life);

        OfferedPriorityActions.For(game.Context(game.Alice)).OfType<PriorityAction.CastSpell>()
            .Any(c => c.Card == spell).Should().Be(payable);
        game.Script(game.Alice).QueueTargets([bear]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [],
            AlternativeCost: PrintedCastCosts.Alternative(spell)))).Should().Be(payable);
        game.Alice.LifeTotal.Should().Be(payable ? 0 : life);
    }

    // The label says where the card is before it says what is paid, so a copy in the hand reads differently.
    [Theory]
    [InlineData("Fireblast", "Cast Fireblast from exile: sacrifice two Mountains rather than pay this spell's mana cost")]
    [InlineData("Akoum Warrior", "Play Akoum Teeth (land) from exile")]
    [InlineData("Mulldrifter", "Evoke Mulldrifter for {2}{U} from exile")]
    public async Task TheLabelNamesTheSourceZone(string name, string label)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");
        var spell = await Permit(game, name, ZoneType.Exile);
        var inHand = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "2U");

        var offers = PriorityLegalActions.Build(game.Context(game.Alice)).CastOptions!;
        offers.Should().ContainSingle(o => o.CardInstanceId == spell.InstanceId && o.Label == label && o.Zone == "Exile");
        offers.Where(o => o.CardInstanceId == inHand.InstanceId).Should().NotBeEmpty()
            .And.OnlyContain(o => !o.Label.Contains("exile") && o.Zone == "Hand");
    }

    [Fact]
    public async Task AnUnpricedPermissionDoesNotGrantSuspendOrFlashback()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var bolt = game.Place(game.Alice, "Rift Bolt", ZoneType.Library);
        var souls = game.Place(game.Alice, "Lingering Souls", ZoneType.Library);
        await ExileTopTwo(game);
        game.AddMana(game.Alice, "2RWB");
        var offers = PriorityLegalActions.Build(game.Context(game.Alice)).CastOptions!;

        offers.Where(o => o.CardInstanceId == bolt.InstanceId || o.CardInstanceId == souls.InstanceId)
            .Should().HaveCount(2).And.OnlyContain(o => o.Kind == "FromExile");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(bolt, [],
            AlternativeCost: PrintedCastCosts.Suspend(bolt)))).Should().BeFalse();
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(souls, [],
            AlternativeCost: new FlashbackAlternativeCost(Majik.Core.ValueObjects.ManaCost.Parse("1B"))))).Should().BeFalse();
    }

    [Fact]
    public async Task OnlyThePermittedSeatCanCastAnOpponentsSpellAndItReturnsToTheOwner()
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Bob, "Fireblast", ZoneType.Exile);
        ExilePlayPermission.GrantUntil(spell, game.Alice, PermittedCastPrice.ItsManaCost,
            ExilePlayExpiry.EndOfTurn, game.Services.EventBus);
        foreach (var player in game.Players)
        {
            game.Place(player, "Mountain");
            game.Place(player, "Mountain");
            if (ReferenceEquals(player, game.Alice)) continue;
            OfferedPriorityActions.For(game.Context(player)).OfType<PriorityAction.CastSpell>()
                .Should().NotContain(c => c.Card == spell);
        }

        game.Script(game.Alice).QueueTargets([game.Carol]);
        await TakeOffer(game, spell, c => c.AlternativeCost is PrintedAlternativeCost);
        await game.ResolveAsync();

        game.Carol.LifeTotal.Should().Be(16);
        game.Bob.Zones.Graveyard.GetCards().Should().Contain(spell);
    }

    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Graveyard)]
    public async Task TheBotChoosesAnOfferedAlternativeInTheForkAndCompletesTheCast(ZoneType zone)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        if (zone == ZoneType.Graveyard) game.Place(game.Alice, "Festival of Embers");
        var spell = await Permit(game, "Snuff Out", zone, stampGraveyard: false);
        game.Place(game.Alice, "Swamp");
        game.Place(game.Bob, "Grizzly Bears");
        var script = new ScriptedAgent { PlainAnswers = true };
        var fork = SandboxGame.From(game.Players, new GameRandom(1),
            seat => seat.Id == game.Alice.Id ? script : new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using var open = fork.Driver.Open();
        var you = fork.State.PlayerFor(game.Alice);
        var foe = fork.State.PlayerFor(game.Bob);
        fork.Driver.SetPosition(you, 1, StepStateType.PreCombatMain);
        var context = fork.Driver.ContextFor(you);
        var bot = new BotPlayerAgent(you, new BotConfig("Default", PrioritySearchEnabled: false));
        var action = await bot.ChoosePriorityActionAsync(context);
        var cast = action.Should().BeOfType<PriorityAction.CastSpell>().Subject;
        cast.Card.InstanceId.Should().Be(spell.InstanceId);
        cast.AlternativeCost.Should().BeOfType<PrintedAlternativeCost>();
        script.QueueTargets([foe.Zones.Battlefield.GetCards().Single()]);
        (await fork.Driver.ActAsync(you, action)).Should().BeTrue(string.Join("; ", script.ActionsReversed));
        await fork.Driver.PriorityRoundAsync();

        foe.Zones.Graveyard.GetCards().Should().ContainSingle(c => c.Name == "Grizzly Bears");
        you.LifeTotal.Should().Be(zone == ZoneType.Graveyard ? 15 : 16);
        spell.Zone.Should().Be(zone);
    }

    [Fact]
    public async Task SavingAnOpenExileOfferAndReplayingTheCastKeepsThePrice()
    {
        GameFacade Position()
        {
            var table = LiveTable.Create(new Seat(Battlefield: ["Swamp"], Graveyard: ["Snuff Out"]),
                new Seat(Battlefield: ["Grizzly Bears"]));
            var spell = table.In(table.Alice, ZoneType.Graveyard, "Snuff Out");
            table.Facade.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Exile);
            ExilePlayPermission.GrantUntil((Card)spell, table.Alice, PermittedCastPrice.ItsManaCost,
                ExilePlayExpiry.EndOfTurn, table.Facade.EventBus);
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(12));
        using var original = Position();
        var opening = await FaceRecoveryGameTests.Drive(original, FaceRecoveryGameTests.Default,
            p => p.PlayerId == original.Alice.Id && p.LegalActions?.CastOptions?.Any(o =>
                o.Kind == "FromExile" && o.Label.Contains("pay 4 life")) == true);
        using var restored = await GameFacade.FromSnapshot(opening, Position);
        var option = restored.RemoteAgentOf(restored.Alice.Id).PendingPayload!.LegalActions!.CastOptions!
            .Single(o => o.Kind == "FromExile" && o.Label.Contains("pay 4 life"));
        option.Label.Should().Contain("pay 4 life");
        option.Zone.Should().Be("Exile");
        await restored.SubmitAsync(new CastSpellCommand(option.CardInstanceId, [], null, null, option.Id)
            { PlayerId = restored.Alice.Id });
    }

    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Library)]
    public async Task KickerAndXAreAnnouncedAtTheirOrdinaryPrices(ZoneType zone)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var burn = await Permit(game, "Burst Lightning", zone);
        game.AddMana(game.Alice, "4R");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await TakeOffer(game, burn, c => c.AdditionalCosts?.SingleOrDefault() is KickerAdditionalCost);
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(16);

        var xSpell = await Permit(game, "Blaze", zone);
        game.AddMana(game.Alice, "3R");
        game.Script(game.Alice).QueueX(3);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await TakeOffer(game, xSpell, c => c.AlternativeCost is null);
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(13);
    }

    [Fact]
    public async Task AFreePlayPermissionCannotPayAnAlternativePriceButCanPayKicker()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");
        var fireblast = game.Place(game.Alice, "Fireblast", ZoneType.Exile);
        var burst = game.Place(game.Alice, "Burst Lightning", ZoneType.Exile);
        foreach (var card in new[] { fireblast, burst })
            ExilePlayPermission.Grant(card, game.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        game.AddMana(game.Alice, "4");

        var casts = OfferedPriorityActions.For(game.Context(game.Alice)).OfType<PriorityAction.CastSpell>();
        casts.Where(c => c.Card == fireblast).Should().ContainSingle()
            .Which.AlternativeCost.Should().BeOfType<ExileCastAlternativeCost>();
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(fireblast, [],
            AlternativeCost: PrintedCastCosts.Alternative(fireblast)))).Should().BeFalse();
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await TakeOffer(game, burst, c => c.AdditionalCosts?.SingleOrDefault() is KickerAdditionalCost);
        await game.ResolveAsync();

        fireblast.Zone.Should().Be(ZoneType.Exile);
        game.Bob.LifeTotal.Should().Be(16);
    }

    private static string PermissionKind(ZoneType zone, string ownKind) => zone switch
    {
        ZoneType.Exile => "FromExile",
        ZoneType.Graveyard => "FromGraveyard",
        _ => ownKind,
    };

    private static async Task<Card> Permit(TestGame game, string name, ZoneType zone,
        bool stampGraveyard = true, bool registerLibrary = true)
    {
        var card = game.Place(game.Alice, name, zone == ZoneType.Exile ? ZoneType.Library : zone);
        switch (zone)
        {
            case ZoneType.Exile:
                game.Place(game.Alice, "Wastes", ZoneType.Library);
                await ExileTopTwo(game);
                break;
            case ZoneType.Graveyard when stampGraveyard:
                using (game.Game.EnterScope())
                    ZonePlayPermissions.CardFromGraveyardUntilEndOfTurn(card, game.Alice);
                break;
            case ZoneType.Library when registerLibrary:
                using (game.Game.EnterScope())
                    LibraryTopPlayPermissions.AddGrant(new object(), game.Alice, TopPlayFilter.Any);
                break;
        }
        card.Zone.Should().Be(zone);
        return card;
    }

    private static async Task ExileTopTwo(TestGame game)
    {
        var impulse = game.Place(game.Alice, Impulse, ZoneType.Hand);
        game.AddMana(game.Alice, "1R");
        (await game.CastAsync(game.Alice, impulse)).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static async Task TakeOffer(TestGame game, ICard card, Func<PriorityAction.CastSpell, bool> matches)
    {
        var cast = OfferedPriorityActions.For(game.Context(game.Alice)).OfType<PriorityAction.CastSpell>()
            .Single(c => c.Card == card && matches(c));
        (await game.ActAsync(game.Alice, cast)).Should().BeTrue();
    }
}
