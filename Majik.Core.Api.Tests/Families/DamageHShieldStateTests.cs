using System.Text.Json;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DamageHShieldStateTests
{
    [Fact]
    public void AGameForkSpendsItsOwnShieldAndAddsCountersToTheSameRegistration()
    {
        using var live = new TestGame();
        var bearer = (Permanent)live.Place(live.Alice, "Rumbling Baloth");
        live.Place(live.Bob, "Grizzly Bears");
        CountersService.Add(bearer, CounterType.Shield);
        live.SetTurn(live.Alice);

        var fork = SandboxGame.From(live.Players, new GameRandom(7), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete, string.Join(", ", fork.State.OccurrenceIssues));
        var copy = PermanentNamed(fork.Game.Players[0], bearer.Name);
        Assert.NotSame(bearer, copy);
        using (fork.Driver.Open())
            SpendTwoShields(copy, PermanentNamed(fork.Game.Players[1], "Grizzly Bears"), fork.Game.Services.Replacements);
        Assert.Equal(1, bearer.Counters.Count(CounterType.Shield));
        Assert.Equal(0, bearer.MarkedDamage);
    }

    [Fact]
    public async Task AShieldFromACastSurvivesSaveAndReplay()
    {
        const string name = "Disciplined Duelist";
        static LiveTable Position()
        {
            var table = LiveTable.Create(
                new Seat(Hand: [name], Battlefield: ["Forest", "Plains", "Island"], Library: ["Forest", "Plains", "Island"]),
                new Seat(Battlefield: ["Grizzly Bears"]));
            table.KeepOpeningHands = true;
            return table;
        }

        var table = Position();
        using var live = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, name);
        GameSnapshot? saved = null;
        string? fingerprint = null;
        table.Observe = prompt =>
        {
            if (saved is null && spell.IsPresentOnBattlefield && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
            {
                Assert.Equal(1, ShieldShown(live, name));
                fingerprint = Fingerprint(live);
                saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()));
            }
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        using var restored = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal(1, ShieldShown(restored, name));
        Assert.Equal(fingerprint, Fingerprint(restored));
        Assert.Equal(saved.Log.Select(entry => entry.Command.GetType()),
            restored.SaveSnapshot().Log.Select(entry => entry.Command.GetType()));

        using (restored.Game.EnterScope())
            SpendTwoShields(PermanentNamed(restored.Alice, name), PermanentNamed(restored.Bob, "Grizzly Bears"),
                restored.Game.Services.Replacements);
        Assert.Equal(1, ShieldShown(live, name));
    }

    [Fact]
    public async Task ShieldCountersProtectAPlaneswalkerAndALandAcrossControlPhasingAndAbilityLoss()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Forest");
        var walker = (Planeswalker)await game.EnterAsync(game.Bob, "Jace Beleren");
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var loyalty = walker.Loyalty;
        CountersService.Add(walker, CounterType.Shield);
        CountersService.Add(land, CounterType.Shield);
        game.Script(game.Alice).QueueChoice(_ => [walker, land]);
        await Proliferate.RunAsync(ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(game.Alice), null));
        Assert.Equal(2, walker.Counters.Count(CounterType.Shield));
        Assert.Equal(2, land.Counters.Count(CounterType.Shield));

        walker.ChangeController(game.Alice);
        game.Services.Effects.Register(AbilityEffects.LoseAll(walker));
        Assert.True(walker.HasLostItsOwnAbilities);
        var reference = walker.Ref;
        walker.SetPhasedStatus(new(game.Alice.Id));
        Assert.False(walker.IsPresentOnBattlefield);
        Assert.Equal(0, DamageFunnel.Deal(walker, 1, attacker));
        Assert.Equal(2, walker.Counters.Count(CounterType.Shield));
        walker.SetPhasedStatus(null);
        Assert.Equal(reference, walker.Ref);
        Assert.Equal(0, DamageFunnel.Deal(walker, 1, attacker));
        Assert.Equal(loyalty + 1, walker.Loyalty);
        Assert.Equal(1, walker.Counters.Count(CounterType.Shield));

        game.SetTurn(game.Bob, StepStateType.PreCombatMain);
        var rain = game.Place(game.Bob, "Stone Rain", ZoneType.Hand);
        game.AddMana(game.Bob, "2R");
        Assert.True(await game.CastAsync(game.Bob, rain, land));
        await game.ResolveAsync();
        Assert.True(land.IsPresentOnBattlefield);
        Assert.Equal(1, land.Counters.Count(CounterType.Shield));
    }

    [Fact]
    public void RedirectedDamageUsesTheRecipientsShieldButTheTokenCopyHasNoCounter()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var guard = (Permanent)game.Place(game.Alice, "Hill Giant");
        CountersService.Add(guard, CounterType.Shield);
        var token = Assert.Single(TokenFactory.CreateCopies(guard, game.Alice));
        Assert.Equal(0, token.Counters.Count(CounterType.Shield));
        game.Services.Replacements.Register(new Redirect(original, guard));

        Assert.Equal(0, DamageFunnel.Deal(original, 1, game.Bob));
        Assert.Equal(0, original.MarkedDamage);
        Assert.Equal(0, guard.MarkedDamage);
        Assert.Equal(0, guard.Counters.Count(CounterType.Shield));
        Assert.Equal(1, DamageFunnel.Deal(original, 1, game.Bob));
        Assert.Equal(1, guard.MarkedDamage);
    }

    private static Permanent PermanentNamed(Player player, string name) =>
        Assert.Single(player.Zones.Battlefield.GetCards().OfType<Permanent>(), card => card.Name == name);

    private static int ShieldShown(GameFacade facade, string name) =>
        Assert.Single(facade.GetState().Players.SelectMany(seat => seat.Battlefield.Cards), card => card.Name == name)
            .Counters?.GetValueOrDefault("Shield") ?? 0;

    private static string Fingerprint(GameFacade facade) =>
        Regex.Replace(StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount), "#[a-f0-9]{6}", "");

    private static void SpendTwoShields(Permanent bearer, Permanent source, ReplacementBus bus)
    {
        CountersService.Add(bearer, CounterType.Shield);
        Assert.Single(bus.Registered<DamageIntent>().OfType<CounterDamagePrevention>(),
            effect => ReferenceEquals(effect.Target, bearer) && effect.Counter == CounterType.Shield);
        Assert.Equal(0, DamageFunnel.Deal(bearer, 1, source));
        Assert.Equal(1, bearer.Counters.Count(CounterType.Shield));
        Assert.Equal(0, DamageFunnel.Deal(bearer, 1, source));
        Assert.Equal(0, bearer.Counters.Count(CounterType.Shield));
        Assert.Equal(1, DamageFunnel.Deal(bearer, 1, source));
    }

    private sealed class Redirect(Permanent from, Permanent to) : IReplacementEffect<DamageIntent>
    {
        public bool OneShot => false;
        public object Tag => this;
        public bool Applies(DamageIntent intent, IReadOnlyList<object> history) => intent.TargetPermanent == from;
        public DamageIntent Replace(DamageIntent intent, IReadOnlyList<object> history) => intent with { TargetCreature = to };
        public DamageIntent Preview(DamageIntent intent, IReadOnlyList<object> history) => Replace(intent, history);
    }
}
