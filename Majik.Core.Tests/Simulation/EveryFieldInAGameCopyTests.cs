using System.Reflection;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

[Trait("Category", "Guard")]
public sealed class EveryFieldInAGameCopyTests
{
    // #6031 — populate even optional identities that happen to be empty in every played position.
    // The inventory and witnesses are the trusted copy's, independent of the rename walk.
    [Fact]
    public void EveryIdentityFieldOnCardsAndPlayersTakesTheCopysName()
    {
        foreach (var field in CopyFields.All)
        {
            var type = Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType;
            if (type != typeof(Guid) && type != typeof(ObjectRef) && type != typeof(Timestamp)
                && type != typeof(DateTime)) continue;
            using var live = new TestGame(carol: new());
            var card = CopyFields.Specimen(live, field, ZoneType.Battlefield);
            var link = (Permanent)live.Place(live.Carol, "Grizzly Bears");
            var position = new FieldPosition(live, card, link);
            CopyFields.Attach(field, position);
            var original = CopyFields.Holder(field, card, live.Alice);
            CopyFields.Seed(field, position, original);
            var before = field.GetValue(original);
            var (game, state) = GameBuilder.BuildCopy(live.Players);
            var names = SeatCanonicalForm.Apply(game);
            var after = field.GetValue(CopyFields.Holder(field, state.CopyOf(card), state.PlayerFor(live.Alice)));
            Assert.True(before is not null && after is not null && !Equals(before, after), CopyFields.Name(field));
            if (before is Guid id) Assert.Equal(names[id], after);
            if (before is ObjectRef) Assert.Equal(state.CopyOf(link).Ref, after);
            Assert.Equal(before, field.GetValue(original));
        }
    }

    [Theory]
    [InlineData(ZoneType.Battlefield, false)]
    [InlineData(ZoneType.Library, false)]
    [InlineData(ZoneType.Battlefield, true)]
    [InlineData(ZoneType.Library, true)]
    public void EachFieldSurvivesTheCopy(ZoneType zone, bool copyAgain)
    {
        var errors = new List<string>();
        foreach (var field in CopyFields.All)
        {
            if (zone == ZoneType.Library && !CopyFields.HasLibrarySpecimen(field.DeclaringType)) continue;
            try
            {
                CheckField(field, zone, copyAgain);
            }
            catch (Exception failure)
            {
                errors.Add($"{CopyFields.Name(field)}: {failure.Message}");
            }
        }
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    private static void CheckField(FieldInfo field, ZoneType zone, bool copyAgain)
    {
        using var game = new TestGame(carol: new());
        var card = CopyFields.Specimen(game, field, zone);
        var link = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var position = new FieldPosition(game, card, link);

        CopyFields.Attach(field, position);
        var holder = CopyFields.Holder(field, card, game.Alice);

        var rule = field.GetCustomAttribute<NotCopiedAttribute>();
        if (rule is null) CopyFields.Seed(field, position, holder);
        else CopyFields.SeedException(field, position, holder, rule);

        var first = GameStateCloner.Clone(game.Players);
        var originalState = copyAgain ? first : null;
        var state = copyAgain ? GameStateCloner.Clone(first.Players) : first;
        if (originalState is not null)
        {
            var parentCard = originalState.CopyOf(card);
            card = (Permanent)parentCard;
            parentCard.MaterializeBehaviour();
            holder = CopyFields.Holder(field, parentCard, originalState.PlayerFor(game.Alice));
            if (rule?.Rule == CopyRule.Remade)
                _ = CopyFields.Reader(field, rule)!.GetValue(holder);
        }

        var copied = state.CopyOf(card);
        copied.MaterializeBehaviour();
        var player = state.PlayerFor(originalState?.PlayerFor(game.Alice) ?? game.Alice);
        FieldCopyComparison.Check(field, holder, CopyFields.Holder(field, copied, player),
            state.PlayerFor, state, new SimServices(player.Game!.Services));
    }

    [Fact]
    public void TransientFieldsAreEmptyInAnArrangedGame()
    {
        using var game = new TestGame();
        ACopyOfAGameSharesNothingTests.Arrange(game);
        game.Enter(game.Alice, "The Huntsman's Redemption");
        TokenFactory.CreateTreasure(game.Bob, game.Services.Zones);

        foreach (var field in CopyFields.All.Where(f => f.GetCustomAttribute<NotCopiedAttribute>()?.Rule == CopyRule.Transient))
        {
            IEnumerable<object> holders = game.Players.Cast<object>().Concat(game.Players
                .SelectMany(p => Enum.GetValues<ZoneType>().Where(z => z != ZoneType.None).SelectMany(z => p.Zones.GetZone(z).GetCards())));
            foreach (var holder in holders.Where(field.DeclaringType!.IsInstanceOfType))
            {
                var empty = field.FieldType.IsValueType ? Activator.CreateInstance(field.FieldType) : null;
                Assert.True(Equals(empty, field.GetValue(holder)), $"{CopyFields.Name(field)} is set in the live position.");
            }
        }
    }

    [Theory]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Exile)]
    public void AnOffBattlefieldCopyHasNoLayerService(ZoneType zone)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Leave(card, zone);

        var state = GameStateCloner.Clone(game.Players);

        Assert.Null(((Permanent)state.CardMap[card.InstanceId]).ActiveEffects);
    }

    // CR 800.4a, 800.4d: the copy still names the card, and no effect there can bring it back.
    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Hand)]
    public async Task ACardThatLeftWithItsOwnerStaysOutOfACopy(ZoneType to)
    {
        using var game = new TestGame(carol: new());
        var hers = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var left = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.BeginStepAsync(Majik.Core.StateMachine.StepStateType.PreCombatMain);
        Assert.True(left.IsCompleted && hers.HasLeftTheGame);

        using var first = new GameCopy(game);
        using var second = first.Fork();
        foreach (var (copy, card) in new[] { (first, first.Of(hers)), (second, second.Of(first.Of(hers))) })
        {
            await copy.MoveAsync(card, to);

            Assert.Null(card.HeldBy);
            Assert.DoesNotContain(card, copy.Game.Players.SelectMany(p => p.Zones.GetZone(to).GetCards()));
        }
    }

    [Fact]
    public async Task ACopiedSagaGetsItsNextLoreCounter()
    {
        using var game = new TestGame();
        var saga = (Permanent)game.Enter(game.Alice, "The Huntsman's Redemption");
        Assert.Equal(1, saga.Counters.Count(CounterType.Lore));
        game.Place(game.Alice, "Forest", ZoneType.Library);
        using var copy = new GameCopy(game, withStack: false);
        await copy.RunTurnAsync(game.Alice, 2);
        Assert.Equal(2, copy.Of(saga).Counters.Count(CounterType.Lore));
        Assert.Equal(1, saga.Counters.Count(CounterType.Lore));
    }
}
