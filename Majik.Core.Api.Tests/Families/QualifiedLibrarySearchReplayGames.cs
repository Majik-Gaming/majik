using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class QualifiedSearchBoundaryTests
{
    [Fact]
    [ExpectsRefusedAnswer(typeof(ChooseOne<ICard>))]
    public async Task AnUnqualifiedSearchMustFindACardInANonemptyLibrary()
    {
        var seat = new TestSeat(Deck: ["Island"]);
        using var game = new TestGame(seat, seat);
        var card = game.Alice.Zones.Library.CardsView.Single();
        var spell = MakeSpell(game, new EffectDef.SearchForLands(ObjectFilter.Any, FoundLandsGo.IntoYourHand) { Reveal = false });
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.Script(game.Alice).QueueLibraryPick(_ => null);
        game.Script(game.Alice).QueueLibraryPick(cards => cards.Single());

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Hand);
        shuffles.Should().ContainSingle();
    }

    [Fact]
    public async Task AStolenEntrantAndItsCopiedTriggerSearchForTheirOwnControllers()
    {
        var stock = new TestSeat(Deck: ["Grizzly Bears"]);
        using var game = new TestGame(stock, stock, stock, dave: stock);
        var you = game.Alice;
        var copier = game.Players[^1];
        var ranger = game.Place(game.Bob, "Borderland Ranger", ZoneType.Hand);
        var forest = game.Place(you, "Forest", ZoneType.Library);
        var plains = game.Place(copier, "Plains", ZoneType.Library);
        game.Script(you).QueueYesNo(true);
        game.Script(copier).QueueYesNo(true);
        var reveals = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(ranger, ZoneType.Hand, ZoneType.Battlefield, you);
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        var stack = game.Services.Stack;
        var original = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
        using (game.Game.EnterScope())
            Assert.NotNull(OntoTheStack.TryCopyTrigger(stack, original, copier, game.Services.EventBus));
        game.Leave(ranger, ZoneType.Exile);
        await game.ResolveAsync();

        reveals.Select(e => (e.Player, e.Card)).Should().Equal((copier, plains), (you, forest));
        shuffles.Select(e => e.Player).Should().Equal(copier, you);
        plains.Zone.Should().Be(ZoneType.Hand);
        forest.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(2, "hand")]
    [InlineData(4, "hand")]
    [InlineData(2, "artifact")]
    [InlineData(4, "artifact")]
    [InlineData(2, "top")]
    [InlineData(4, "top")]
    [InlineData(2, "split")]
    [InlineData(4, "split")]
    public async Task ALibraryOnlySearchCanReplayAndForkAtThePrivatePick(int seats, string destination)
    {
        const int seed = 82;
        var (spell, wanted, alternate, land, sources) = destination switch
        {
            "top" => ("Mystical Tutor", "Opt", "Lightning Bolt", "Island", 1),
            "split" => ("Cultivate", "Wastes", "Forest", "Forest", 3),
            "artifact" => ("Fabricate", "Sphere of the Suns", "Mind Stone", "Island", 3),
            _ => ("Call the Gatewatch", "Jace Beleren", "Garruk Wildspeaker", "Plains", 3),
        };
        var saveAt = destination == "split" ? 2 : 1;

        LiveTable Position()
        {
            var caster = new Seat(Hand: [spell], Battlefield: [.. Enumerable.Repeat(land, sources)],
                Library: ["Island", "Grizzly Bears", .. Enumerable.Repeat(alternate, 12), .. Enumerable.Repeat(wanted, 12)]);
            var table = seats == 4 ? LiveTable.Create(caster, new Seat(), new Seat(), new Seat())
                : LiveTable.Create(caster, new Seat());
            table.KeepOpeningHands = true;
            return table;
        }

        static string Print(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var source = table.In(table.Alice, ZoneType.Hand, spell);
        GameSnapshot? saved = null;
        PromptDto? picked = null;
        string? atSave = null, resolved = null;
        var picks = 0;
        table.Observe = prompt =>
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand)))
            {
                if (++picks != saveAt) return;
                picked = prompt;
                atSave = Print(live);
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) resolved ??= Print(live);
        };
        table.LibraryPickAnswer = prompt =>
            new ChooseLibraryPickCommand(prompt.Candidates!.First(card => card.Name == (picks < saveAt ? alternate : wanted)).InstanceId);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(source)));

        table.Problems.Should().BeEmpty();
        picked.Should().NotBeNull();
        picked!.PlayerId.Should().Be(table.Alice.Id);
        table.Prompts.Where(prompt => prompt.PlayerId != table.Alice.Id).Should().OnlyContain(prompt => prompt.LibraryView == null);
        resolved.Should().NotBeNull().And.NotBe(atSave);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        (await Restore(snapshot, Position, seed, atSave!, picked, wanted)).Should().Be(resolved);
        (await Restore(snapshot, Position, seed, atSave!, picked, alternate)).Should().NotBe(resolved);
    }
}
