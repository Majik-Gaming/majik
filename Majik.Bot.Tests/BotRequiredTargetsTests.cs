using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>A harm that must have several targets ("destroy six target creatures", CR 601.2c) takes the bot's own once its
/// opponents have too few. Neither bot casts or activates one unless what opponents lose is worth more.</summary>
[Trait("Category", "Guard")]
public sealed class BotRequiredTargetsTests
{
    private static readonly string[] Things =
        ["Grizzly Bears", "Hill Giant", "Craw Wurm", "Grizzly Bears", "Hill Giant", "Craw Wurm", "Mind Stone", "Mind Stone",
            "Glorious Anthem", "Glorious Anthem"];

    private static TestGame Table(int seats = 2)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Plains", 20)]);
        var game = new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
        foreach (var land in new[] { "Plains", "Island", "Swamp", "Mountain", "Forest" })
            for (var i = 0; i < 3; i++) game.Place(game.Alice, land);
        game.SetTurn(game.Alice);
        return game;
    }

    private static List<Permanent> Put(TestGame game, Player owner, params string[] names) =>
        [.. names.Select(name => (Permanent)game.Place(owner, name))];

    private static async Task<bool> Takes(TestGame game, bool client, Func<PriorityAction, bool> wanted)
    {
        var context = game.Context(game.Alice);
        return client
            ? LegalActionEnumerator.ForPriority(context, game.Alice).Any(wanted)
            : wanted(await new HeuristicBotAgent().ChoosePriorityActionAsync(context));
    }

    private static Task<bool> Casts(TestGame game, bool client, ICard spell) =>
        Takes(game, client, action => action is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, spell));

    private static List<string> Spells() =>
        [.. BotDefinitionCards.InDefinedNamespace()
            .Where(d => d.Faces is [{ Spell: { } spell }] && Harms(spell.Effect) is { } slot
                && slot < spell.Targets.Count && spell.Targets[slot] is { Min: > 1, Filter: ZoneSelector })
            .Select(d => d.Name).Order(StringComparer.Ordinal)];

    private static int? Harms(EffectDef effect) => effect is EffectDef.Sequence sequence
        ? sequence.Steps.Select(Harms).FirstOrDefault(slot => slot is not null)
        : effect.DescribeRecipientChange() is { Helps: false, Who: Affected.Target target } ? target.Slot : null;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("ReleaseCohortFiltered", "check")]
    public async Task EveryDefinedHarmOfSeveral_IsHeldWithOnlyTheBotsOwn_AndCastAtOpponents(bool client)
    {
        var names = Spells();
        var filter = CardFilter.Current;
        if (!filter.IsActive) names.Should().Contain(["Hex", "Dust to Dust", "Rain of Salt", "Peace and Quiet", "Rack and Ruin", "Into the Core",
            "Violent Ultimatum", "Undo"]);
        var wrong = new List<string>();
        foreach (var name in names.Where(filter.Lists))
        {
            using var game = Table();
            Put(game, game.Alice, Things);
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            // The empty stack makes a counterspell available to discard without offering a second play.
            if (game.Context(game.Alice).SpellDefinitions?.Invoke(spell, game.Alice)?.AdditionalCostsOrEmpty
                    .Any(cost => cost is IChooseCardToDiscardCost) == true)
                game.Place(game.Alice, "Cancel", ZoneType.Hand);
            if (await Casts(game, client, spell)) wrong.Add($"{name}: cast at its own");
            Put(game, game.Bob, [.. Things, "Forest", "Forest"]);
            if (!await Casts(game, client, spell)) wrong.Add($"{name}: held with enough to take");
        }
        wrong.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task HexTakesTheBotsLeastForFiveOfTheOthers(bool client, int seats)
    {
        using var game = Table(seats);
        var wurm = Put(game, game.Alice, "Craw Wurm", "Grizzly Bears", "Hill Giant");
        var spell = game.Place(game.Alice, "Hex", ZoneType.Hand);
        var theirs = Put(game, game.Players[^1], "Hill Giant");
        (await Casts(game, client, spell)).Should().BeFalse("one Giant is not worth five of its own");
        theirs.AddRange(Put(game, game.Bob, "Hill Giant", "Craw Wurm", "Hill Giant", "Hill Giant"));
        (await Casts(game, client, spell)).Should().BeTrue("five for one Bear is meant");

        game.SetAgent(game.Alice, client ? new BotPlayerAgent(game.Alice, new BotConfig("Default")) : new HeuristicBotAgent());
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        theirs.Should().OnlyContain(p => p.Zone == ZoneType.Graveyard);
        wurm.Select(p => p.Zone).Should().Equal(ZoneType.Battlefield, ZoneType.Graveyard, ZoneType.Battlefield);
    }

    // A free cast from hand (CR 608.2g) is judged by the rule both bots share.
    [Fact]
    public void AFreeCastCountsItsOwnToo()
    {
        using var game = Table();
        Put(game, game.Alice, "Mind Stone");
        Put(game, game.Bob, "Mind Stone");
        var spell = game.Place(game.Alice, "Dust to Dust", ZoneType.Hand);
        CastJudge.WouldCast(game.Context(game.Alice), spell).Should().BeFalse("one of its own for one of theirs");
        Put(game, game.Bob, "Mind Stone");
        CastJudge.WouldCast(game.Context(game.Alice), spell).Should().BeTrue();
    }

    // CR 702.12b: an indestructible permanent is a legal target that loses nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatCantBeDestroyedIsNoGain_ButFillsTheCount(bool client)
    {
        using var game = Table();
        var mine = Put(game, game.Alice, "Mind Stone");
        var ingot = Put(game, game.Bob, "Darksteel Ingot", "Darksteel Ingot");
        var spell = game.Place(game.Alice, "Rack and Ruin", ZoneType.Hand);
        (await Casts(game, client, spell)).Should().BeFalse();
        var stone = Put(game, game.Bob, "Mind Stone");
        (await Casts(game, client, spell)).Should().BeTrue();

        game.SetAgent(game.Alice, client ? new BotPlayerAgent(game.Alice, new BotConfig("Default")) : new HeuristicBotAgent());
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        (stone[0].Zone, mine[0].Zone).Should().Be((ZoneType.Graveyard, ZoneType.Battlefield));
        ingot.Should().OnlyContain(p => p.Zone == ZoneType.Battlefield);
    }

    // Up to three: the ones it can destroy first, and no indestructible one for nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpToThreeSkipsTheIndestructible(bool client)
    {
        using var game = Table();
        var bears = Put(game, game.Bob, "Grizzly Bears", "Darksteel Myr", "Hill Giant");
        game.SetAgent(game.Alice, client ? new BotPlayerAgent(game.Alice, new BotConfig("Default")) : new HeuristicBotAgent());
        var aimed = new List<object>();
        game.Services.EventBus.Subscribe<Core.Domain.DomainEvents.TargetsChosenEvent>(e => aimed.AddRange(e.Targets));
        game.Enter(game.Alice, "Armaggon, Future Shark");
        await game.ResolveAsync();
        aimed.Cast<Target>().Select(t => t.TargetObject).Should().BeEquivalentTo([bears[2], bears[0]]);
    }

    // "Up to" spells: held with nothing to take, then aimed at every opposing permanent the count allows and at none of its own.
    [Theory]
    [InlineData(false, "Barrier Breach", "Glorious Anthem", 3)]
    [InlineData(true, "Barrier Breach", "Glorious Anthem", 3)]
    [InlineData(false, "Sylvan Reclamation", "Mind Stone", 2)]
    [InlineData(true, "Sylvan Reclamation", "Mind Stone", 2)]
    [InlineData(false, "Sea God's Scorn", "Hill Giant", 3)]
    [InlineData(true, "Sea God's Scorn", "Hill Giant", 3)]
    [InlineData(false, "Early Frost", "Forest", 3)]
    [InlineData(true, "Early Frost", "Forest", 3)]
    public async Task UpToAFewTakesOnlyOpponents(bool client, string name, string thing, int most)
    {
        using var game = Table(4);
        var mine = Put(game, game.Alice, thing, thing);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        (await Casts(game, client, spell)).Should().BeFalse("only its own could be named");
        var theirs = game.Players.Skip(1).SelectMany(foe => Put(game, foe, thing, thing)).ToList();
        (await Casts(game, client, spell)).Should().BeTrue();

        game.SetAgent(game.Alice, client ? new BotPlayerAgent(game.Alice, new BotConfig("Default")) : new HeuristicBotAgent());
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        theirs.Count(p => p.Zone != ZoneType.Battlefield || p.IsTapped).Should().Be(most);
        mine.Should().OnlyContain(p => p.Zone == ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WintermoonMesaIsNotSacrificedToTapItsOwnLands(bool client)
    {
        using var game = Table();
        var mesa = (Permanent)game.Place(game.Alice, "Wintermoon Mesa");
        bool Mesa(PriorityAction action) => action is PriorityAction.ActivateAbility activate && ReferenceEquals(activate.Ability.Source, mesa);
        (await Takes(game, client, Mesa)).Should().BeFalse();
        Put(game, game.Bob, "Forest");
        (await Takes(game, client, Mesa)).Should().BeFalse();
    }
}
