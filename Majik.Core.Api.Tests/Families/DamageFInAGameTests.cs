using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class DamageFInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PariahRedirectsUnpreventableDamageAndKeepsItsSource(int seats)
    {
        using var game = Open(seats);
        var host = (Creature)game.Place(game.Alice, "Hill Giant");
        var aura = (Permanent)game.Place(game.Alice, "Pariah");
        var source = game.Place(game.Bob, "Child of Night");
        using var scope = game.Game.EnterScope();
        aura.AttachTo(host);
        DamageFunnel.DamageCantBePreventedThisTurn(game.Services.Replacements);

        await DamageFunnel.DealWithResultAsync(game.Alice, 3, ResolutionContext(), source);
        Assert.Equal((3, 20, 23), (host.Damage, game.Alice.LifeTotal, game.Bob.LifeTotal));

        game.Leave(host, ZoneType.Exile);
        await DamageFunnel.DealWithResultAsync(game.Alice, 3, ResolutionContext(), source);
        Assert.Equal((17, 26), (game.Alice.LifeTotal, game.Bob.LifeTotal));

        Majik.Core.Abilities.ResolutionContext ResolutionContext() =>
            Majik.Core.Abilities.ResolutionContext.For(game.Bob, null, game.Context(), null);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoPariahsAskOnceForTheWholeEvent(int seats)
    {
        using var game = Open(seats);
        using var scope = game.Game.EnterScope();
        var first = (Permanent)game.Place(game.Alice, "Wall of Stone");
        var second = (Permanent)game.Place(game.Alice, "Hill Giant");
        ((Permanent)game.Place(game.Alice, "Pariah")).AttachTo(first);
        ((Permanent)game.Place(game.Alice, "Pariah")).AttachTo(second);
        var source = game.Place(game.Bob, "Hill Giant");
        var another = game.Place(game.Bob, "Wind Drake");
        game.Script(game.Alice).QueueReplacementOrder(0);

        var events = await DamageFunnel.DealTogetherAsync([new(game.Alice, 1, source), new(game.Alice, 2, another)],
            Majik.Core.Abilities.ResolutionContext.For(game.Bob, null, game.Context(), null));

        Assert.Equal(events[0].Recipient, events[1].Recipient);
        Assert.Equal(3, first.MarkedDamage + second.MarkedDamage);
        Assert.Single(game.Script(game.Alice).ReplacementOrdersAsked);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReflectDamageUsesOneEventWithSeveralRecipients(int seats)
    {
        using var game = Open(seats);
        using var scope = game.Game.EnterScope();
        var source = game.Place(game.Bob, "Hill Giant");
        var target = (Permanent)game.Place(game.Alice, "Wall of Stone");
        game.Script(game.Alice).QueueFromPile(source);
        await ScenarioKit.Cast(game, game.Alice, "Reflect Damage", "3RW");
        await game.ResolveAsync();
        var context = Majik.Core.Abilities.ResolutionContext.For(game.Bob, null, game.Context(), null);

        var events = await DamageFunnel.DealTogetherAsync([new(game.Alice, 2, source), new(target, 3, source)], context);

        Assert.All(events, hit => Assert.Same(game.Bob, hit.Recipient));
        Assert.Equal((20, 15, 0), (game.Alice.LifeTotal, game.Bob.LifeTotal, target.MarkedDamage));
        await DamageFunnel.DealWithResultAsync(game.Alice, 2, context, source);
        Assert.Equal(18, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData("Pariah", 2)]
    [InlineData("Pariah", 4)]
    [InlineData("Treacherous Link", 2)]
    [InlineData("Treacherous Link", 4)]
    public async Task TheAttackerStaysTheSourceOfTheCombatDamage(string name, int seats)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains", "Plains"], Commanders: ["Isamaru, Hound of Konda"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, format: GameFormat.Commander);
        var (you, foe) = (game.Alice, game.Bob);
        var commander = (Permanent)game.Place(foe, game.CommandersOf(foe)[0]);
        var slith = (Permanent)game.Place(foe, "Slith Firewalker");
        commander.ClearSummoningSickness();
        slith.ClearSummoningSickness();
        var host = (Permanent)game.Place(you, "Wall of Stone");
        var linked = name != "Pariah";
        ((Permanent)game.Place(linked ? foe : you, name)).AttachTo(host);
        var hits = game.Record<CombatDamageDealtEvent>();
        // One creature is blocked by the linked host; the other reaches the player by itself.
        game.Script(foe).QueueAttackers(new CombatPlan(linked ? [new(slith, you)] : [new(slith, you), new(commander, you)]));
        game.Script(you).QueueBlockers(new BlockPlan(linked ? [new(host, slith)] : []));
        await game.RunTurnAsync(foe);

        var taken = hits.Where(hit => ReferenceEquals(hit.Target, host) || hit.TargetPlayer == you).ToArray();
        Assert.Equal(linked ? [slith] : [slith, commander], taken.Select(hit => hit.Source));
        Assert.All(taken, hit => Assert.Same(linked ? you : host, (object?)hit.TargetPlayer ?? hit.Target));
        Assert.Equal((linked ? 39 : 40, linked ? 1 : 0), (you.LifeTotal, slith.Counters.Count(CounterType.PlusOnePlusOne)));
        Assert.Equal(0, game.Game.Commanders!.CombatDamageDealt(commander.InstanceId, you.Id));
    }

    [Theory]
    [InlineData("Alice", null)]
    [InlineData("Bob", null)]
    [InlineData("Carol", "Palisade Giant")]
    [InlineData("Dan", "Wall of Stone")]
    public async Task AConcessionDuringTheOrderQuestionLeavesTheDamageWhereItCanGo(string leaver, string? recipient)
    {
        var (table, hits) = Position();
        using var game = table.Facade;
        var bolt = table.In(table.Alice, ZoneType.Hand, "Lightning Bolt");
        table.PreferTargets.Add(table.Bob.Id);
        Task? departure = null;
        GameSnapshot? saved = null;
        string? state = null;
        table.CancelPrompt = prompt =>
        {
            if (departure is not null || prompt.ModeOptions is not { Count: 2 }) return false;
            Assert.Equal(table.Bob.Id, prompt.PlayerId);
            departure = game.ConcedeAsync(game.Seats.Single(seat => seat.Name == leaver).Id);
            return true;
        };
        table.Observe = prompt =>
        {
            if (saved is not null || departure is null || !game.LiveStack.IsEmpty
                || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            state = Fingerprint(game);
            saved = game.SaveSnapshot();
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(bolt)), maxTurns: 2);

        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.Equal(recipient is null ? [] : new[] { recipient }, hits);
        Assert.NotNull(saved);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Table.Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal(state, Fingerprint(replay));

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    // Bob chooses between Pariah on Carol's creature and Palisade Giant.
    private static (LiveTable Table, List<string?> Hits) Position()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(360725010));
        var table = LiveTable.Create(new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]),
            new Seat(Battlefield: ["Pariah", "Palisade Giant"]), new Seat(Battlefield: ["Wall of Stone"]), new Seat());
        table.KeepOpeningHands = true;
        ((Permanent)table.In(table.Bob, ZoneType.Battlefield, "Pariah"))
            .AttachTo((Permanent)table.In(table.Carol, ZoneType.Battlefield, "Wall of Stone"));
        var hits = new List<string?>();
        table.Facade.EventBus.Subscribe<DamageDealtEvent>(hit => hits.Add(hit.TargetCard?.Name ?? hit.TargetPlayer?.Name));
        return (table, hits);
    }

    private static TestGame Open(int seats)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains"]);
        var extra = seats == 4 ? seat : null;
        return new TestGame(seat, seat, extra, dave: extra);
    }

}
