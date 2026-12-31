using System.Collections.Immutable;
using System.Reflection;
using FluentAssertions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

public sealed class AssistBotCastTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void OneOfferOnAFortyPermanentBoard()
    {
        using var game = new TestGame();
        for (var i = 0; i < 20; i++)
        {
            game.Place(game.Alice, "Forest");
            game.Place(game.Bob, "Wastes");
        }
        var card = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var context = game.Context();
        string? refusal = null;
        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            refusal = new OfferDryRun(context, game.Services.Effects).WhyNotCast(card, alternative: null, additional: null);
        }).AtMost(62_800);
        refusal.Should().BeNull();
        output.WriteLine($"{bytes} bytes for one Grizzly Bears cast offer");
    }

    [Theory]
    [InlineData(false, 2, false)]
    [InlineData(false, 4, false)]
    [InlineData(true, 2, false)]
    [InlineData(true, 4, false)]
    [InlineData(false, 4, true)]
    [InlineData(true, 4, true)]
    public async Task TheBotsAnnounceOnlyAnXTheyCanPay(bool desktop, int seats, bool teammate)
    {
        var teams = teammate ? ImmutableDictionary<int, int>.Empty.Add(0, 1).Add(1, 1).Add(2, 2).Add(3, 2) : null;
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, seatTeams: teams);
        var caster = game.Alice;
        var helper = game.Bob;
        var card = game.Place(caster, "The Crowd Goes Wild", ZoneType.Hand);
        game.Place(caster, "Forest");
        game.Place(caster, "Grizzly Bears");
        game.Place(helper, "Wastes");
        game.SetAgent(caster, Bot(caster, desktop));
        game.SetAgent(helper, Bot(helper, desktop));
        var reversals = game.Record<CastReversedEvent>();
        var casts = game.Record<SpellCastEvent>();

        await game.ResolveAsync();

        reversals.Should().NotContain(e => e.Card == card);
        if (teammate)
            casts.Should().ContainSingle(e => e.Spell.Card == card && e.Spell.ChosenX == 1);
        else
            casts.Should().NotContain(e => e.Spell.Card == card && e.Spell.ChosenX > 0);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task OpponentsHelpOnlyWhenTheCounterProtectsThem(bool desktop, bool protectsHelper)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var card = game.Place(game.Alice, "Out of Bounds", ZoneType.Hand);
        game.Place(game.Alice, "Island");
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Wastes");
        var shock = game.Place(game.Carol, "Shock", ZoneType.Hand);
        game.AddMana(game.Carol, "{R}");
        (await game.CastAsync(game.Carol, shock, protectsHelper ? game.Bob : game.Alice)).Should().BeTrue();
        game.SetAgent(game.Alice, Bot(game.Alice, desktop));
        game.SetAgent(game.Bob, Bot(game.Bob, desktop));
        var reversals = game.Record<CastReversedEvent>();
        var casts = game.Record<SpellCastEvent>();

        await game.ResolveAsync();

        reversals.Should().NotContain(e => e.Card == card);
        casts.Any(e => e.Spell.Card == card).Should().Be(protectsHelper);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotCountsOnATeammatesWholeShareForX(bool desktop)
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 1).Add(1, 1).Add(2, 2).Add(3, 2);
        using var game = new TestGame(carol: new(), dave: new(), seatTeams: teams);
        var card = game.Place(game.Alice, "The Crowd Goes Wild", ZoneType.Hand);
        game.Place(game.Alice, "Forest");
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Wastes");
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Grizzly Bears");
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Wastes");
        game.SetAgent(game.Alice, Bot(game.Alice, desktop));
        game.SetAgent(game.Bob, Bot(game.Bob, desktop));
        var reversals = game.Record<CastReversedEvent>();
        var casts = game.Record<SpellCastEvent>();

        await game.ResolveAsync();

        reversals.Should().BeEmpty();
        casts.Should().ContainSingle(e => e.Spell.Card == card).Which.Spell.ChosenX.Should().Be(5);
    }

    // The bots' own memory of a cast that came back: what is still where it was is not proposed again this turn.
    [Theory]
    [InlineData(false, ZoneType.Hand)]
    [InlineData(true, ZoneType.Hand)]
    [InlineData(true, ZoneType.Exile)]
    public async Task AHelperThatChangesTheirMindDoesNotCauseARetryInTheSameTurn(bool desktop, ZoneType from)
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 1).Add(1, 1).Add(2, 2).Add(3, 2);
        using var game = new TestGame(carol: new(), dave: new(), seatTeams: teams);
        var card = game.Place(game.Alice, "The Crowd Goes Wild", from);
        if (from == ZoneType.Exile)
            card.GrantRuntimeExileCast(game.Alice, Majik.Core.Costs.PermittedCastPrice.ItsManaCost);
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Wastes");
        var helper = Bot(game.Bob, desktop);
        var proxy = SeatProxies.Over<ChangesMind>(helper);
        ((ChangesMind)(object)proxy).Inner = helper;
        game.SetAgent(game.Alice, Bot(game.Alice, desktop));
        game.SetAgent(game.Bob, proxy);
        var reversals = game.Record<CastReversedEvent>();

        await game.ResolveAsync();
        await game.BeginStepAsync(StepStateType.PostCombatMain);

        reversals.Should().ContainSingle(e => e.Card == card && e.Reason.Contains("unpaid mana after assist"));
        card.Zone.Should().Be(from);
    }

    public class ChangesMind : DispatchProxy
    {
        internal IPlayerAgent Inner = null!;
        private int _asked;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IPlayerAgent.ChooseXAsync) && ++_asked % 2 == 0)
                return Task.FromResult(0);
            try { return method.Invoke(Inner, args); }
            catch (TargetInvocationException e) when (e.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }
    }

    private static IPlayerAgent Bot(Player player, bool desktop) =>
        desktop ? new BotPlayerAgent(player, new BotConfig("Assist test")) : new HeuristicBotAgent();
}
