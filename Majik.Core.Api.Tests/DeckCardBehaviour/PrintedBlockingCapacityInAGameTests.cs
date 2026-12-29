using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(PrintedSelfBlockingFamily.FamilyName)]
public sealed class PrintedBlockingCapacityInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => new CardLineGame(async (name, lines) =>
    {
        foreach (var line in lines)
        {
            if (name == Werewolf)
            {
                await BlockWithWerewolf(transform: line.Text.StartsWith("Fibrous Entangler:", StringComparison.Ordinal));
                continue;
            }

            if (line.Parameters == "unlimited")
            {
                await PlaysBlockingCapacity(name, 5, 5);
                continue;
            }
            var additional = int.Parse(line.Parameters, System.Globalization.CultureInfo.InvariantCulture);
            await PlaysBlockingCapacity(name, additional + 2, additional + 1);
        }
    });

    [Theory]
    [Validates("Avatar of Hope", 3)]
    [Validates("Foriysian Brigade", 1)]
    [Validates("Foriysian Interceptor", 3)]
    [Validates("Ghastbark Twins", 2)]
    [Validates("Guardian of the Gateless", 2)]
    [Validates("Ironfist Crusher", 1)]
    [Validates("Knight of Sorrows", 1)]
    [Validates("Lairwatch Giant", 1)]
    [Validates("Night Market Guard", 1)]
    [Validates("Palace Guard", 1)]
    [Validates("Selesnya Sagittars", 2)]
    [Validates("Spike-Tailed Ceratops", 1)]
    [Validates("Thoughtweft Trio", 3)]
    [Validates("Trueheart Duelist", 1)]
    [Validates("Two-Headed Dragon", 3)]
    [Validates("Two-Headed Giant of Foriys", 2)]
    [Validates("Wall of Glare", 2)]
    [Validates("Watcher in the Web", 2)]
    [InlineData("Avatar of Hope", 5, 5)]
    [InlineData("Foriysian Brigade", 3, 2)]
    [InlineData("Foriysian Interceptor", 3, 2)]
    [InlineData("Ghastbark Twins", 3, 2)]
    [InlineData("Guardian of the Gateless", 5, 5)]
    [InlineData("Ironfist Crusher", 5, 5)]
    [InlineData("Knight of Sorrows", 3, 2)]
    [InlineData("Lairwatch Giant", 3, 2)]
    [InlineData("Night Market Guard", 3, 2)]
    [InlineData("Palace Guard", 5, 5)]
    [InlineData("Selesnya Sagittars", 3, 2)]
    [InlineData("Spike-Tailed Ceratops", 3, 2)]
    [InlineData("Thoughtweft Trio", 5, 5)]
    [InlineData("Trueheart Duelist", 3, 2)]
    [InlineData("Two-Headed Dragon", 3, 2)]
    [InlineData("Two-Headed Giant of Foriys", 3, 2)]
    [InlineData("Wall of Glare", 5, 5)]
    [InlineData("Watcher in the Web", 9, 8)]
    public async Task PrintedSelfPermissionCommitsDistinctPairs(string name, int attackers, int capacity)
        => await PlaysBlockingCapacity(name, attackers, capacity);

    private static async Task PlaysBlockingCapacity(string name, int attackers, int capacity)
    {
        var table = Battlefield(new Seat(Battlefield: [name]), attackers);
        using var facade = table.Facade;
        var blocker = Find(table, name);
        var committed = Declare(table, blocker, capacity);

        await table.RunAsync(_ => null);

        table.Problems.Should().BeEmpty();
        Offer(table, blocker).MaxAttackers.Should().Be(capacity);
        committed.Should().Equal(table.Attack.Take(capacity));
        table.Bob.LifeTotal.Should().Be(20 - (attackers - capacity));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Avatar of Hope", 1)]
    public async Task AvatarOfHopeCostsSixLessAtThreeLife(int seats)
    {
        using var seating = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var avatar = game.Place(game.Alice, "Avatar of Hope", ZoneType.Hand);
        game.Alice.LifeTotal = 4;
        game.AddMana(game.Alice, "WW");
        (await game.CastAsync(game.Alice, avatar)).Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(2);

        // CR 601.2f: the reduction is applied when the cost to cast is determined.
        game.Alice.LifeTotal = 3;
        (await game.CastAsync(game.Alice, avatar)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
        avatar.Zone.Should().Be(ZoneType.Battlefield);
    }

    private const string Werewolf = "Tangleclaw Werewolf // Fibrous Entangler";

    [Fact]
    [Validates(Werewolf, 1)]
    public async Task TangleclawHasItsFrontFacePermission() => await BlockWithWerewolf(transform: false);

    [Fact]
    [Validates(Werewolf, 5)]
    public async Task FibrousEntanglerHasItsOwnPermissionAfterTransforming() => await BlockWithWerewolf(transform: true);

    private static async Task BlockWithWerewolf(bool transform)
    {
        var table = Battlefield(new Seat(Battlefield: [Werewolf, .. Enumerable.Repeat("Forest", 7)]));
        using var facade = table.Facade;
        var blocker = Find(table, Werewolf);
        var committed = Declare(table, blocker, 2);
        var sent = false;
        await table.RunAsync(_ => null, prompt =>
        {
            if (!transform || sent || facade.CurrentPhase != StepStateType.DeclareAttackers) return null;
            sent = true;
            return Activate(prompt, blocker);
        });

        table.Problems.Should().BeEmpty();
        sent.Should().Be(transform);
        blocker.Name.Should().Be(transform ? "Fibrous Entangler" : "Tangleclaw Werewolf");
        Offer(table, blocker).MaxAttackers.Should().Be(2);
        committed.Should().Equal(table.Attack.Take(2));
    }

    [Theory]
    [Validates("Anurid Swarmsnapper", 2)]
    [Validates("Coastline Chimera", 2)]
    [Validates("Luminous Guardian", 2)]
    [Validates("Mounted Archers", 2)]
    [InlineData("Anurid Swarmsnapper", "Forest", 2)]
    [InlineData("Coastline Chimera", "Plains", 2)]
    [InlineData("Luminous Guardian", "Wastes", 2)]
    [InlineData("Mounted Archers", "Plains", 1)]
    public async Task TwoPaidActivationsAddAndExpire(string name, string land, int manaPerActivation)
    {
        var table = Battlefield(new Seat(Battlefield: [name, .. Enumerable.Repeat(land, 2 * manaPerActivation)]),
            attackerName: "Darksteel Myr");
        using var facade = table.Facade;
        var blocker = Find(table, name);
        var committed = Declare(table, blocker, 3);
        var sent = 0;
        var declarations = 0;
        table.Observe = prompt =>
        {
            if (prompt.BlockOptions is null) return;
            if (++declarations == 1)
                table.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.Name == land)
                    .Should().OnlyContain(c => c.IsTapped);
            else table.Blocks.Clear();
        };
        await table.RunAsync(_ => null, prompt =>
        {
            if (sent >= 2 || facade.CurrentPhase != StepStateType.DeclareAttackers || !table.AliceTurn
                || table.StackCount != 0) return null;
            sent++;
            return BlockActivation(prompt, blocker);
        }, maxTurns: 3);

        table.Problems.Should().BeEmpty();
        sent.Should().Be(2);
        Offers(table, blocker).Select(o => o.MaxAttackers).Should().Equal(3, 1);
        committed.Should().Equal(table.Attack);
    }

    [Theory]
    [Validates("Act of Heroism", 1)]
    [Validates("Give No Ground", 1)]
    [Validates("Valor Made Real", 1)]
    [InlineData("Act of Heroism", 2, 2, 3, true, 2)]
    [InlineData("Give No Ground", 4, 2, 7, false, 4)]
    [InlineData("Valor Made Real", 4, 0, 1, false, 1)]
    public async Task ResolvedSpellGrantsCapacityFromTheGraveyard(string name, int capacity,
        int power, int toughness, bool untaps, int mana)
    {
        var table = Battlefield(new Seat(Hand: [name],
            Battlefield: ["Darksteel Myr", .. Enumerable.Repeat("Plains", mana)]), attackers: 4);
        using var facade = table.Facade;
        var spell = table.In(table.Bob, ZoneType.Hand, name);
        var blocker = Find(table, "Darksteel Myr");
        if (untaps) blocker.Tap();
        table.PreferTargets.Add(blocker.InstanceId);
        var committed = Declare(table, blocker, capacity);
        table.Observe = prompt =>
        {
            if (prompt.BlockOptions is null) return;
            spell.Zone.Should().Be(ZoneType.Graveyard);
            blocker.IsTapped.Should().BeFalse();
            blocker.GetEffectivePower().Should().Be(power);
            blocker.GetEffectiveToughness().Should().Be(toughness);
        };

        await table.RunAsync(_ => null, _ =>
            spell.Zone == ZoneType.Hand && facade.CurrentPhase == StepStateType.DeclareAttackers
                ? LiveTable.Cast(spell) : null);

        table.Problems.Should().BeEmpty();
        Offer(table, blocker).MaxAttackers.Should().Be(capacity);
        committed.Should().Equal(table.Attack.Take(capacity));
        blocker.Zone.Should().Be(ZoneType.Battlefield);
        table.Bob.Game!.Services.Effects.BlockingCapacity(blocker).Should().Be(1L);
        blocker.GetEffectivePower().Should().Be(0);
        blocker.GetEffectiveToughness().Should().Be(1);
    }

    [Fact]
    public async Task LosingPrintedAbilitiesKeepsTheResolvedSpellsPermission() =>
        await BlockAfterAbilityLoss("Merfolk Trickster");

    [Fact]
    public async Task DressDownRemovesOnlyThePrintedPermission() =>
        await BlockAfterAbilityLoss("Dress Down");

    private static async Task BlockAfterAbilityLoss(string removal)
    {
        var table = LiveTable.Create(new Seat(Hand: [removal],
                Battlefield: ["Memnite", "Memnite", "Memnite", "Island", "Island"]),
            new Seat(Hand: ["Act of Heroism"], Battlefield: ["Knight of Sorrows", "Plains", "Plains"]));
        using var facade = table.Facade;
        table.Attack.AddRange(table.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == "Memnite")
            .Select(c => c.InstanceId));
        var blocker = Find(table, "Knight of Sorrows");
        var act = table.In(table.Bob, ZoneType.Hand, "Act of Heroism");
        var strip = table.In(table.Alice, ZoneType.Hand, removal);
        table.PreferTargets.Add(blocker.InstanceId);
        var committed = Declare(table, blocker, 2);
        await table.RunAsync(_ => strip.Zone == ZoneType.Hand && facade.CurrentPhase == StepStateType.DeclareAttackers
                ? LiveTable.Cast(strip) : null,
            _ => act.Zone == ZoneType.Hand && strip.Zone == ZoneType.Battlefield && table.StackCount == 0
                && facade.CurrentPhase == StepStateType.DeclareAttackers ? LiveTable.Cast(act) : null);

        table.Problems.Should().BeEmpty();
        Offer(table, blocker).MaxAttackers.Should().Be(2);
        committed.Should().Equal(table.Attack.Take(2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BlinkingBeforeResolutionLosesTheOldSourceOrTarget(bool activation)
    {
        var name = activation ? "Mounted Archers" : "Grizzly Bears";
        var table = Battlefield(new Seat(Hand: activation ? ["Ephemerate"] : ["Act of Heroism", "Ephemerate"],
            Battlefield: [name, "Plains", "Plains", "Plains"]));
        using var facade = table.Facade;
        var blocker = Find(table, name);
        var original = blocker.Ref;
        table.PreferTargets.Add(blocker.InstanceId);
        var act = activation ? null : table.In(table.Bob, ZoneType.Hand, "Act of Heroism");
        var blink = table.In(table.Bob, ZoneType.Hand, "Ephemerate");
        var sent = false;
        var responded = false;
        await table.RunAsync(_ => null, prompt =>
        {
            if (facade.CurrentPhase != StepStateType.DeclareAttackers) return null;
            if (!sent)
            {
                sent = true;
                return act is null ? BlockActivation(prompt, blocker) : LiveTable.Cast(act);
            }
            if (responded || table.StackCount != 1) return null;
            responded = true;
            return LiveTable.Cast(blink);
        });

        table.Problems.Should().BeEmpty();
        responded.Should().BeTrue();
        blocker.Ref.Should().NotBe(original);
        Offer(table, blocker).MaxAttackers.Should().Be(1);
    }

    [Fact]
    public async Task CloneCopiesPrintedPermissionWithoutTheSpellsGrant()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Act of Heroism", "Clone"],
            Battlefield: ["Plains", "Plains", "Island", "Island", "Island", "Island"]),
            new Seat(Battlefield: ["Knight of Sorrows", "Memnite", "Memnite", "Memnite"]));
        using var facade = table.Facade;
        var knight = Find(table, "Knight of Sorrows");
        var act = table.In(table.Alice, ZoneType.Hand, "Act of Heroism");
        var clone = (Permanent)table.In(table.Alice, ZoneType.Hand, "Clone");
        table.PreferTargets.Add(knight.InstanceId);
        var attackers = table.Bob.Zones.Battlefield.GetCards().Where(c => c.Name == "Memnite")
            .Select(c => c.InstanceId).ToArray();
        table.BobAttacks.AddRange(attackers.Select(a => (a, (Func<Guid>)(() => table.Alice.Id))));
        table.Blocks.AddRange(attackers.Take(2).Select(a => (clone.InstanceId, a)));
        (long? Original, long? Copy)? observed = null;

        await table.RunAsync(_ =>
        {
            if (!table.IsMain || table.StackCount != 0) return null;
            if (act.Zone == ZoneType.Hand) return LiveTable.Cast(act);
            if (clone.Zone == ZoneType.Hand) return LiveTable.Cast(clone);
            var effects = table.Alice.Game!.Services.Effects;
            observed ??= (effects.BlockingCapacity(knight), effects.BlockingCapacity(clone));
            return null;
        }, maxTurns: 2);

        table.Problems.Should().BeEmpty();
        Assert.Equal<(long?, long?)?>((3, 2), observed);
        Offer(table, clone).MaxAttackers.Should().Be(2);
        table.Alice.LifeTotal.Should().Be(19);
    }

    [Fact]
    public async Task EmbalmedDuelistBlocksTwoOnTheFollowingTurn()
    {
        var table = LiveTable.Create(new Seat(Graveyard: ["Trueheart Duelist"],
                Battlefield: ["Plains", "Plains", "Plains"]),
            new Seat(Battlefield: ["Memnite", "Memnite", "Memnite"]));
        using var facade = table.Facade;
        var card = table.In(table.Alice, ZoneType.Graveyard, "Trueheart Duelist");
        var attackers = table.Bob.Zones.Battlefield.GetCards().Select(c => c.InstanceId).ToArray();
        table.BobAttacks.AddRange(attackers.Select(a => (a, (Func<Guid>)(() => table.Alice.Id))));
        Permanent? token = null;
        var sent = false;
        await table.RunAsync(prompt =>
        {
            if (!table.IsMain || table.StackCount != 0) return null;
            if (!sent)
            {
                sent = true;
                return Activate(prompt, card);
            }
            if (token is not null) return null;
            token = table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.IsToken);
            table.Blocks.AddRange(attackers.Take(2).Select(a => (token.InstanceId, a)));
            return null;
        }, maxTurns: 2);

        table.Problems.Should().BeEmpty();
        token.Should().NotBeNull();
        Offer(table, token!).MaxAttackers.Should().Be(2);
        table.Alice.LifeTotal.Should().Be(19);
    }

    private static LiveTable Battlefield(Seat defender, int attackers = 3, string attackerName = "Memnite")
    {
        var table = LiveTable.Create(new Seat(Battlefield: Enumerable.Repeat(attackerName, attackers).ToArray()), defender);
        table.Attack.AddRange(table.Alice.Zones.Battlefield.GetCards().Select(c => c.InstanceId));
        return table;
    }

    private static Permanent Find(LiveTable table, string name) =>
        (Permanent)table.In(table.Bob, ZoneType.Battlefield, name);

    private static List<Guid> Declare(LiveTable table, Permanent blocker, int count)
    {
        table.Blocks.AddRange(table.Attack.Take(count).Select(a => (blocker.InstanceId, a)));
        var committed = new List<Guid>();
        table.Facade.EventBus.Subscribe<CreatureBlocksEvent>(e =>
        {
            if (e.Blocker.InstanceId == blocker.InstanceId) committed.Add(e.BlockedAttacker.InstanceId);
        });
        return committed;
    }

    private static IEnumerable<BlockOptionDto> Offers(LiveTable table, Permanent blocker) =>
        table.Prompts.SelectMany(p => p.BlockOptions ?? []).Where(o => o.BlockerId == blocker.InstanceId);

    private static BlockOptionDto Offer(LiveTable table, Permanent blocker) => Offers(table, blocker).Single();

    private static ActivateAbilityCommand Activate(PromptDto prompt, ICard card) =>
        new(card.InstanceId, prompt.LegalActions!.ActivatableAbilities.Single(a => a.PermanentInstanceId == card.InstanceId).AbilityId);

    private static ActivateAbilityCommand BlockActivation(PromptDto prompt, ICard card)
    {
        var ids = card.Abilities.OfType<ActivatedAbility>()
            .Where(a => a.Definition is ActivatedAbilityDef { Effect: EffectDef.BlockCapacityThisTurn })
            .Select(a => a.Id).ToHashSet();
        var offer = prompt.LegalActions!.ActivatableAbilities.Single(a => ids.Contains(a.AbilityId));
        return new ActivateAbilityCommand(card.InstanceId, offer.AbilityId);
    }
}
