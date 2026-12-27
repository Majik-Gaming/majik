using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Effects;

public sealed class CountedTokenEntryTests
{
    [Theory]
    [InlineData(0, 4, 0, 0)]
    [InlineData(3, null, 1, 0)]
    [InlineData(3, 0, 1, 0)]
    [InlineData(3, 1, 1, 1)]
    [InlineData(2, 4, 1, 4)]
    public async Task OneAwaitedCreationUsesTheReplacedControllerSpecAndCount(
        int requested, int? adjusted, int passes, int entered)
    {
        using var game = new TestGame();
        var spec = new TokenFactory.TokenSpec(4, 4, [CardSubtype.Beast]);
        var bird = new TokenFactory.TokenSpec(2, 3, [CardSubtype.Bird], ["Flying"]);
        var seen = new List<TokenCreationIntent>();
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (_, _) => true, (_, _) => throw new InvalidOperationException("Use the awaited replacement."),
            async (intent, _, _) =>
            {
                await Task.Yield();
                seen.Add(intent);
                return adjusted is int count ? intent with { Count = count, Controller = game.Bob, Spec = bird } : null;
            }));
        var moves = game.Record<CardMovedEvent>();

        var batch = await TokenFactory.CreateEntrantsAsync(spec, game.Alice, requested,
            new(game.Alice, null, null, []), entersTapped: true);

        seen.Should().HaveCount(passes).And.OnlyContain(intent =>
            intent.Count == requested && intent.Controller == game.Alice && intent.Spec == spec);
        batch.Entrants.Should().HaveCount(entered).And.OnlyHaveUniqueItems(receipt => receipt.Object);
        batch.Entrants.Should().OnlyContain(receipt => receipt.Object == receipt.Card.Ref);
        foreach (var receipt in batch.Entrants)
        {
            var token = receipt.Card.Should().BeOfType<Creature>().Subject;
            token.Zone.Should().Be(ZoneType.Battlefield);
            token.Owner.Should().BeSameAs(game.Bob);
            token.Controller.Should().BeSameAs(game.Bob);
            token.Name.Should().Be("Bird Token");
            token.Subtypes.Should().ContainSingle().Which.Should().Be(CardSubtype.Bird);
            (token.Power, token.Toughness).Should().Be((2, 3));
            token.IsTapped.Should().BeTrue();
            var effects = game.Services.Effects;
            effects.EffectiveKeywords(token).Should().Contain("Flying");
        }
        moves.Select(move => move.ArrivedCard).Should().Equal(batch.Entrants.Select(receipt => receipt.Card));
        if (entered > 1)
        {
            moves[0].Simultaneous.Should().NotBeNull();
            moves.Should().OnlyContain(move => ReferenceEquals(move.Simultaneous, moves[0].Simultaneous));
        }
    }

    [Fact]
    public async Task ReceiptsExcludeReplacedEntriesAndTokensContributedByAnEntryReplacement()
    {
        using var game = new TestGame();
        var built = new List<Permanent>();
        var spec = new TokenFactory.TokenSpec(4, 4, [CardSubtype.Beast], Abilities: (token, _) =>
        {
            built.Add(token);
            return [];
        });
        var bird = new TokenFactory.TokenSpec(1, 1, [CardSubtype.Bird]);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => intent.ToZone == ZoneType.Battlefield && intent.Card.Name == spec.Name,
            (_, _) => throw new InvalidOperationException("Use the awaited replacement."),
            async (intent, _, ctx) =>
            {
                if (ReferenceEquals(intent.Card, built[1])) return intent with { ToZone = ZoneType.Exile };
                if (!ReferenceEquals(intent.Card, built[2])) return intent;
                await TokenFactory.CreateOnBattlefieldAsync(bird, game.Bob, ctx);
                return null;
            }));
        var moves = game.Record<CardMovedEvent>();

        var batch = await TokenFactory.CreateEntrantsAsync(spec, game.Alice, 4, new(game.Alice, null, null, []));

        built.Should().HaveCount(4);
        batch.Entrants.Select(receipt => receipt.Card).Should().Equal(built[0], built[3]);
        batch.Entrants.Should().OnlyContain(receipt => receipt.Object == receipt.Card.Ref);
        var entered = moves.Where(move => move.ToZone == ZoneType.Battlefield).ToList();
        entered.Select(move => move.ArrivedCard.Name).Should().BeEquivalentTo("Beast Token", "Beast Token", "Bird Token");
        entered[0].Simultaneous.Should().NotBeNull();
        entered.Should().OnlyContain(move => ReferenceEquals(move.Simultaneous, entered[0].Simultaneous));
        moves.Should().ContainSingle(move => move.ArrivedCard == built[1] && move.ToZone == ZoneType.Exile);
        moves.Should().NotContain(move => move.ArrivedCard == built[2]);
    }

    [Fact]
    public async Task ReceiptsCannotBeRequestedFromAnUncommittedBatch()
    {
        using var game = new TestGame();
        var replaced = 0;
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (_, _) => true, (intent, _) => { replaced++; return intent; }));
        var spec = new TokenFactory.TokenSpec(4, 4, Named: "Beast Token");
        using (game.Services.Zones.Simultaneously())
        {
            Func<Task> create = async () => await TokenFactory.CreateEntrantsAsync(spec, game.Alice, 2,
                new(game.Alice, null, null, []));
            await create.Should().ThrowAsync<InvalidOperationException>().WithMessage("*entry receipts*");
        }
        replaced.Should().Be(0);
    }

    [Fact]
    public async Task ReceiptsKeepTheIncarnationThatEnteredBeforeAnyEntryNotification()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Parallel Lives");
        var built = new List<Permanent>();
        ObjectRef siblingEntry = default;
        var spec = new TokenFactory.TokenSpec(4, 4, Abilities: (token, _) =>
        {
            built.Add(token);
            if (built.Count == 1)
                token.ZoneChanged += (from, to) =>
                {
                    if (from != ZoneType.None || to != ZoneType.Battlefield) return;
                    var sibling = built[1];
                    siblingEntry = sibling.Ref;
                    game.Services.Zones.MoveCard(sibling, ZoneType.Battlefield, ZoneType.Exile);
                };
            return [];
        }, Named: "Receipt Beast Token");

        var batch = await TokenFactory.CreateEntrantsAsync(spec, game.Alice, new(game.Alice, null, null, []));

        batch.Entrants.Select(receipt => receipt.Card).Should().Equal(built);
        batch.Entrants[0].Object.Should().Be(built[0].Ref);
        built[1].Zone.Should().Be(ZoneType.Exile);
        batch.Entrants[1].Object.Should().Be(siblingEntry).And.NotBe(built[1].Ref);
    }

    [Theory]
    [InlineData(1, false, false)]
    [InlineData(2, true, false)]
    [InlineData(2, false, true)]
    public async Task SingleCommittedEntryIsInTheBattlefieldBeforeItsCallback(
        int requested, bool reduceCount, bool cancelSibling)
    {
        using var game = new TestGame();
        var built = new List<Permanent>();
        ObjectRef entry = default;
        var spec = new TokenFactory.TokenSpec(4, 4, Abilities: (token, _) =>
        {
            built.Add(token);
            if (built.Count == 1)
                token.ZoneChanged += (from, to) =>
                {
                    if (from != ZoneType.None || to != ZoneType.Battlefield) return;
                    entry = token.Ref;
                    game.Services.Zones.MoveCard(token, ZoneType.Battlefield, ZoneType.Exile);
                };
            return [];
        }, Named: "Receipt Beast Token");
        if (reduceCount)
            game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
                (_, _) => true, (intent, _) => intent with { Count = 1 }));
        if (cancelSibling)
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (intent, _) => built.Count == 2 && ReferenceEquals(intent.Card, built[1]), (_, _) => null));

        var batch = await TokenFactory.CreateEntrantsAsync(spec, game.Alice, requested,
            new(game.Alice, null, null, []));

        var receipt = batch.Entrants.Should().ContainSingle().Subject;
        receipt.Card.Should().BeSameAs(built[0]);
        receipt.Object.Should().Be(entry).And.NotBe(receipt.Card.Ref);
        receipt.Card.Zone.Should().Be(ZoneType.Exile);
        game.Alice.Zones.Battlefield.ContainsCard(receipt.Card).Should().BeFalse();
        game.Alice.Zones.Exile.ContainsCard(receipt.Card).Should().BeTrue();
    }
}
