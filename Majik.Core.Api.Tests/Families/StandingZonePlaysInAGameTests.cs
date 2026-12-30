using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StandingZonePlaysInAGameTests
{
    private const string Augur = "Augur of Autumn";
    private const string Greenwarden = "Ancient Greenwarden";
    private static readonly StandingZonePlayFamily PermissionFamily = new();
    private static readonly LibraryTopLookFamily LookFamily = new();

    internal static IEnumerable<StandingZonePlayDef> PermissionFrames(CardEntity card) =>
        PrintedLines.Of(card).Select(line => PermissionFamily.Read(card, line))
            .OfType<LineReading>().SelectMany(read => PermissionFamily.Define(read)!.Value.OfType<StandingZonePlayDef>());

    internal static async Task PlayPrintedPermissions(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        foreach (var frame in PermissionFrames(card))
        {
            using var game = new TestGame(playersGame: true);
            Table.Count();
            if (card.Power == "*") game.Place(game.Alice, "Plains");
            var source = game.Place(game.Alice, name, ZoneType.Hand);
            game.AddMana(game.Alice, "12WWUUBBRRGG");
            Assert.True(await game.CastAsync(game.Alice, source));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Battlefield, source.Zone);

            var top = game.Place(game.Alice, frame.Action == StandingZoneAction.PlayLand ? "Forest" : "Grizzly Bears", frame.From);
            if (frame.From == ZoneType.Library)
            {
                var look = PrintedLines.Of(card).Select(line => LookFamily.Read(card, line))
                    .OfType<LineReading>().SingleOrDefault();
                Assert.True(SeatCardView.Of(game.Alice, top).MayKnowFace);
                foreach (var other in game.Players.Where(p => p != game.Alice))
                    Assert.Equal(look?.Parameters == "public", SeatCardView.Of(other, top).MayKnowFace);
            }

            if (frame.While == StandingZoneCondition.Coven)
            {
                Assert.DoesNotContain(top.InstanceId, Legal(game, game.Alice).CastableCardIds);
                game.Place(game.Alice, "Ornithopter");
                game.Place(game.Alice, "Llanowar Elves");
            }
            if (frame.While == StandingZoneCondition.AttachedToCreature)
            {
                Assert.DoesNotContain(top.InstanceId, Legal(game, game.Alice).CastableCardIds);
                var bearer = game.Place(game.Alice, "Hill Giant");
                var equip = Assert.Single(source.Abilities.OfType<EquipActivatedAbility>());
                Assert.True(await game.ActivateAsync(game.Alice, equip, bearer));
                await game.ResolveAsync();
            }
            if (frame.While == StandingZoneCondition.OpponentControlsMoreLands)
            {
                Assert.DoesNotContain(top.InstanceId, Legal(game, game.Alice).PlayableLandIds);
                game.Place(game.Bob, "Island");
            }

            var life = game.Alice.LifeTotal;
            if (frame.Action == StandingZoneAction.PlayLand)
            {
                Assert.Contains(top.InstanceId, Legal(game, game.Alice).PlayableLandIds);
                Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(top)));
                await game.ResolveAsync();
            }
            else
            {
                game.AddMana(game.Alice, "1G");
                Assert.Contains(top.InstanceId, Legal(game, game.Alice).CastableCardIds);
                Assert.True(await game.CastAsync(game.Alice, top));
                await game.ResolveAsync();
            }
            Assert.Equal(ZoneType.Battlefield, top.Zone);
            if (card.OracleText!.Contains("a land you control enters, you gain 1 life.", StringComparison.Ordinal))
                Assert.Equal(life + 1, game.Alice.LifeTotal);
            if (card.Power == "*" && source is Permanent counter)
                Assert.Equal((2, 2), (counter.GetEffectivePower(), counter.GetEffectiveToughness()));
            if (card.OracleText.Contains("You may play an additional land on each of your turns.", StringComparison.Ordinal))
            {
                var another = game.Place(game.Alice, "Island", ZoneType.Hand);
                Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(another)));
                Assert.False(game.Context(game.Alice).LandPlayAvailable);
            }
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStandingGraveyardPermissionOffersOnlyLandsAndUsesTheTurnLandPlay(int seats)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra);
        var player = game.Alice;
        game.Place(player, Greenwarden);
        var land = game.Place(player, "Forest", ZoneType.Graveyard);
        var spell = game.Place(player, "Grizzly Bears", ZoneType.Graveyard);
        var hand = game.Place(player, "Island", ZoneType.Hand);
        game.AddMana(player, "1G");

        var legal = PriorityLegalActions.Build(game.Context(player));
        Assert.Contains(land.InstanceId, legal.PlayableLandIds);
        Assert.DoesNotContain(spell.InstanceId, legal.CastableCardIds);
        Assert.True(await game.ActAsync(player, new PriorityAction.PlayLand(land)));
        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.DoesNotContain(hand.InstanceId, PriorityLegalActions.Build(game.Context(player)).PlayableLandIds);
        Assert.False(await game.ActAsync(player, new PriorityAction.PlayLand(hand)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AugurPlaysEveryPrintedLine(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        await PlayPrintedPermissions(Augur);
    }

    [Theory]
    [InlineData(ZoneType.Graveyard, false, 2)]
    [InlineData(ZoneType.Graveyard, false, 4)]
    [InlineData(ZoneType.Library, false, 2)]
    [InlineData(ZoneType.Library, true, 4)]
    public async Task AModalCardUsesOnlyTheFaceCoveredByThePermission(ZoneType zone, bool coven, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var player = game.Alice;
        game.Place(player, zone == ZoneType.Graveyard ? "Crucible of Worlds" : Augur);
        if (coven)
        {
            game.Place(player, "Ornithopter");
            game.Place(player, "Llanowar Elves");
        }
        var card = game.Place(player, "Kazandu Mammoth", zone);
        game.AddMana(player, "1GG");
        Assert.DoesNotContain(card.InstanceId, Legal(game, player).PlayableLandIds);
        var options = PriorityLegalActions.BuildWithOptions(game.Context(player)).CastOptions;
        Assert.Contains(options, option => option.Card == card && option is { BackFace: true });
        Assert.Equal(coven, options.Any(option => option.Card == card && option.BackFace != true));
        Assert.True(await game.ActAsync(player, new PriorityAction.CastSpell(card, []) { MdfcBackFace = true }));
        var land = Assert.Single(player.Zones.Battlefield.CardsView, current => current.Name == "Kazandu Valley");
        Assert.True(Rules.PlayPermissions.IsLand(land, backFace: false));
        Assert.DoesNotContain(card, player.Zones.GetZone(zone).CardsView);
        Assert.False(game.Context(player).LandPlayAvailable);
    }

    [Fact]
    [SecondEffectCase]
    public async Task TopLandPermissionsOverlapAndFollowTheirOwnControllers()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var augur = (Permanent)game.Place(game.Alice, Augur);
        var courser = game.Place(game.Alice, "Courser of Kruphix");
        var top = game.Place(game.Alice, "Forest", ZoneType.Library);
        var newTop = game.Place(game.Carol, "Island", ZoneType.Library);
        Assert.Contains(top.InstanceId, Legal(game, game.Alice).PlayableLandIds);
        Assert.True(SeatCardView.Of(game.Bob, top).MayKnowFace);
        var copy = (Permanent)game.Place(game.Bob, "Mind Stone");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, augur);
        var copyTop = game.Place(game.Bob, "Swamp", ZoneType.Library);
        Assert.True(SeatCardView.Of(game.Bob, copyTop).MayKnowFace);
        Assert.False(SeatCardView.Of(game.Alice, copyTop).MayKnowFace);

        game.Services.Effects.Register(ControlEffects.Gain(augur, game.Carol));
        Assert.Contains(top.InstanceId, Legal(game, game.Alice).PlayableLandIds);
        game.Leave(courser, ZoneType.Graveyard);
        Assert.DoesNotContain(top.InstanceId, Legal(game, game.Alice).PlayableLandIds);
        Assert.False(SeatCardView.Of(game.Alice, top).MayKnowFace);
        Assert.True(SeatCardView.Of(game.Carol, newTop).MayKnowFace);
        Assert.False(SeatCardView.Of(game.Bob, newTop).MayKnowFace);
        Assert.False(await game.ActAsync(game.Carol, new PriorityAction.PlayLand(newTop)));
        game.SetTurn(game.Carol);
        Assert.True(await game.ActAsync(game.Carol, new PriorityAction.PlayLand(newTop)));

        var departure = game.Game.ConcedeWhenNextChecked(game.Carol);
        game.CheckStateBasedActions();
        await game.ResolveAsync();
        await departure.WaitAsync(HangGuard.Bound);
        Assert.Same(game.Alice, augur.Controller);
        Assert.False(SeatCardView.Of(game.Carol, top).MayKnowFace);
        Assert.True(SeatCardView.Of(game.Alice, top).MayKnowFace);
        game.Leave(augur, ZoneType.Exile);
        Assert.False(SeatCardView.Of(game.Alice, top).MayKnowFace);
        game.MoveOntoBattlefield(game.Alice, augur);
        Assert.True(SeatCardView.Of(game.Alice, top).MayKnowFace);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LosingCovenInPaymentDoesNotExposeTheNextTopOrUndoTheCast(int seats)
    {
        var actor = new Seat(Battlefield: [Augur, "Ornithopter", "Wild Cantor"],
            Library: Enumerable.Repeat("Llanowar Elves", 12).ToArray(), Wastes: 0);
        var table = seats == 4 ? LiveTable.Create(actor, new Seat(), new Seat(), new Seat()) : LiveTable.Create(actor, new Seat());
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var cantor = table.In(table.Alice, ZoneType.Battlefield, "Wild Cantor");
        ICard? cast = null;
        ICard? next = null;
        bool seenDuringPayment = false;
        bool seenAtCommit = false;
        var paid = false;
        table.ManaAnswer = _ =>
        {
            seenDuringPayment = SeatCardView.Of(table.Alice, next!).MayKnowFace;
            paid = true;
            return new ChooseManaCommand([cantor.InstanceId]);
        };
        facade.EventBus.Subscribe<SpellCastEvent>(firing =>
        {
            if (firing.Spell.Card == cast) seenAtCommit = SeatCardView.Of(table.Alice, next!).MayKnowFace;
        });
        await table.RunAsync(prompt =>
        {
            if (cast is not null || !table.AliceTurn || !table.IsMain || prompt.LegalActions is not { } legal) return null;
            cast = table.Alice.Zones.Library.CardsView[0];
            next = table.Alice.Zones.Library.CardsView[1];
            Assert.Contains(cast.InstanceId, legal.CastableCardIds);
            Assert.True(SeatCardView.Of(table.Alice, cast).MayKnowFace);
            Assert.All(facade.Seats.Skip(1), other => Assert.False(SeatCardView.Of(other, cast).MayKnowFace));
            return LiveTable.Cast(cast);
        });

        Assert.Empty(table.Problems);
        Assert.True(paid);
        Assert.False(seenDuringPayment);
        Assert.True(seenAtCommit);
        Assert.Equal(ZoneType.Graveyard, cantor.Zone);
        Assert.Equal(ZoneType.Battlefield, cast!.Zone);
    }

    [Fact]
    [SecondEffectCase]
    public void AConditionalPermissionReadsDistinctEffectivePowersOnItsOwnFork()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Augur);
        game.Place(game.Alice, "Grizzly Bears");
        var small = (Permanent)game.Place(game.Alice, "Ornithopter");
        var top = game.Place(game.Alice, "Llanowar Elves", ZoneType.Library);
        game.AddMana(game.Alice, "G");
        Assert.DoesNotContain(top.InstanceId, Legal(game, game.Alice).CastableCardIds);

        var duplicate = (Permanent)game.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == "Grizzly Bears");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(duplicate, -3, 0));
        Assert.Contains(top.InstanceId, Legal(game, game.Alice).CastableCardIds);

        var copy = SandboxGame.From(game.Game.Players, new GameRandom(71), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using (copy.Driver.Open())
        {
            var player = copy.State.PlayerFor(game.Alice);
            var copiedTop = copy.State.CardMap[top.InstanceId];
            Assert.True(Rules.LibraryTopPlayPermissions.MayCastTopCard(player, copiedTop));
            copy.Game.Services.Zones.MoveCardTo(copy.State.CardMap[small.InstanceId], ZoneType.Graveyard);
            Assert.False(Rules.LibraryTopPlayPermissions.MayCastTopCard(player, copiedTop));
        }
        Assert.Contains(top.InstanceId, Legal(game, game.Alice).CastableCardIds);
    }

    [Fact]
    [SecondEffectCase]
    public async Task ACreaturePermissionCannotCastItsAdventure()
    {
        using var game = new TestGame(playersGame: true);
        var player = game.Alice;
        game.Place(player, Augur);
        game.Place(player, "Ornithopter");
        game.Place(player, "Llanowar Elves");
        var card = game.Place(player, "Brightcap Badger // Fungus Frolic", ZoneType.Library);
        game.AddMana(player, "8GG");

        var offer = Assert.Single(PriorityLegalActions.BuildWithOptions(game.Context(player)).CastOptions,
            option => option.Card == card);
        Assert.Equal("normal", offer.Id);
        Assert.True(await game.CastAsync(player, card));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, card.Zone);
    }

    [Fact]
    [SecondEffectCase]
    public async Task TheLandComparisonStopsWhenTheOnlyOpponentWithMoreLandsLeaves()
    {
        using var game = new TestGame(carol: new(), dave: new(), playersGame: true);
        var player = game.Alice;
        game.Place(player, "Verge Rangers");
        var top = game.Place(player, "Forest", ZoneType.Library);
        game.Place(player, "Forest");
        game.Place(game.Bob, "Swamp");
        Assert.DoesNotContain(top.InstanceId, Legal(game, player).PlayableLandIds);
        game.Place(game.Bob, "Island");
        Assert.Contains(top.InstanceId, Legal(game, player).PlayableLandIds);

        var departure = game.Game.ConcedeWhenNextChecked(game.Bob);
        game.CheckStateBasedActions();
        await game.ResolveAsync();
        await departure.WaitAsync(HangGuard.Bound);
        Assert.DoesNotContain(top.InstanceId, Legal(game, player).PlayableLandIds);
        Assert.True(SeatCardView.Of(player, top).MayKnowFace);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsUseTheVisibleTopLandBeforeAHandLandAndCanCastTheNextCreature(bool client, bool backFace)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Augur);
        game.Place(you, "Ornithopter");
        game.Place(you, "Llanowar Elves");
        game.Place(you, "Forest");
        var land = game.Place(you, backFace ? "Kazandu Mammoth" : "Forest", ZoneType.Library);
        var spell = game.Place(you, "Grizzly Bears", ZoneType.Library);
        game.Place(you, "Island", ZoneType.Hand);
        game.Place(game.Bob, Augur);
        var opponentTop = game.Place(game.Bob, "Swamp", ZoneType.Library);
        IPlayerAgent bot = client
            ? new Majik.Bot.BotPlayerAgent(you, new Majik.Bot.BotConfig("Default", PrioritySearchEnabled: false))
            : new HeuristicBotAgent();

        Assert.False(SeatCardView.Of(you, opponentTop).MayKnowFace);
        var first = await bot.ChoosePriorityActionAsync(game.Context(you));
        Assert.Same(land, LandPlayPreference.CardIn(first));
        Assert.True(await game.ActAsync(you, first));
        game.AddMana(you, "1G");
        var second = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, second.Card);
        Assert.True(await game.ActAsync(you, second));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, spell.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void GraveyardOffersInspectEachLandOnceAndDoNotChangeTheGame(int count)
    {
        using var game = new TestGame();
        var player = game.Alice;
        var checkedFaces = 0;
        Rules.ZonePlayPermissions.Add(new object(), player, new Rules.ZonePlayPermission
        {
            From = ZoneType.Graveyard,
            Lands = _ => { checkedFaces++; return true; },
        });
        for (var i = 0; i < count; i++) game.Place(player, "Forest", ZoneType.Graveyard);
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);

        Assert.Equal(count, Rules.PlayPermissions.Lands(player, game.Players, player).Count());
        Assert.Equal(count, checkedFaces);
        Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
    }

    // CR 702.26b. A phased-out source gives neither the look nor a play, and gives both again as it phases in.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APhasedOutSourceGivesNoLookAndNoPlay(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var augur = (Permanent)game.Place(game.Alice, Augur);
        var courser = (Permanent)game.Place(game.Alice, "Courser of Kruphix");
        var crucible = (Permanent)game.Place(game.Alice, "Crucible of Worlds");
        // Coven holds without the Augur (powers 0, 1 and 3), so only its phased status refuses the cast.
        foreach (var creature in new[] { "Ornithopter", "Llanowar Elves", "Hill Giant" }) game.Place(game.Alice, creature);
        game.AddMana(game.Alice, "G");
        var elves = game.Place(game.Alice, "Llanowar Elves", ZoneType.Library);
        var land = game.Place(game.Alice, "Forest", ZoneType.Library);
        var buried = game.Place(game.Alice, "Island", ZoneType.Graveyard);
        Sees(true, true, elves);
        Assert.Contains(elves.InstanceId, Legal(game, game.Alice).CastableCardIds);
        Assert.Contains(buried.InstanceId, Legal(game, game.Alice).PlayableLandIds);

        var gone = new PhasedStatus(game.Alice.Id);
        courser.SetPhasedStatus(gone);
        Sees(true, false, elves);
        augur.SetPhasedStatus(gone);
        crucible.SetPhasedStatus(gone);
        Sees(false, false, elves);
        Assert.DoesNotContain(elves.InstanceId, Legal(game, game.Alice).CastableCardIds);
        Assert.DoesNotContain(buried.InstanceId, Legal(game, game.Alice).PlayableLandIds);
        Assert.False(await game.CastAsync(game.Alice, elves));
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(buried)));

        augur.SetPhasedStatus(null);
        Sees(true, false, elves);
        Assert.True(await game.CastAsync(game.Alice, elves));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, elves.Zone);

        Assert.Contains(land.InstanceId, Legal(game, game.Alice).PlayableLandIds);
        augur.SetPhasedStatus(gone);
        Assert.DoesNotContain(land.InstanceId, Legal(game, game.Alice).PlayableLandIds);
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land)));
        courser.SetPhasedStatus(null);
        Sees(true, true, land);
        crucible.SetPhasedStatus(null);
        Assert.Contains(land.InstanceId, Legal(game, game.Alice).PlayableLandIds);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(buried)));

        void Sees(bool own, bool others, Card top)
        {
            foreach (var player in game.Players)
                Assert.Equal(player == game.Alice ? own : others, SeatCardView.Of(player, top).MayKnowFace);
        }
    }

    private static Majik.Core.Api.Dtos.LegalActionsDto Legal(TestGame game, Player player) =>
        PriorityLegalActions.Build(game.Context(player));
}
