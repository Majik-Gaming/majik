using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Cards leave the graveyard of the ability's controller in one move (CR 603.2c, 603.10a); a land of theirs and a
/// creature card of an opponent's are the near misses.</summary>
internal sealed class GraveyardDepartureEventGame : TriggerEventGame
{
    internal const string Head = "Whenever one or more artifact and/or creature cards leave your graveyard";

    internal override string Id => "graveyard-departures";
    internal override IReadOnlyList<string> Heads => [Head];

    // An instant or sorcery card is neither of the two kinds the head counts, so taking one triggers nothing.
    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        then is MillThenTakeInstructionGame
            || then is ReturnFromGraveyardInstructionGame && words.Contains("from their graveyard", StringComparison.Ordinal)
            || words.Contains("from your graveyard", StringComparison.Ordinal)
            && !words.Contains("target instant or sorcery card from your graveyard", StringComparison.Ordinal)
            ? "CR 603.2: taking a card out of the graveyard triggers it again." : null;

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var opponent = game.Players.First(player => player != you);
        var creature = game.Place(you, "Memnite", ZoneType.Graveyard);
        var artifact = game.Place(you, "Howling Mine", ZoneType.Graveyard);
        var land = game.Place(you, "Forest", ZoneType.Graveyard);
        var theirs = game.Place(opponent, "Grizzly Bears", ZoneType.Graveyard);
        var pending = game.Services.Triggers.PendingCount;

        await Exile(game, you, land, theirs);
        Assert.DoesNotContain(game.Services.Triggers.QueuedSince(pending), ability => ability.Source == source);

        await Exile(game, you, creature, artifact);
        Assert.Single(game.Services.Triggers.QueuedSince(pending), ability => ability.Source == source);

        var happened = watch();
        await game.ResolveAsync();
        happened(1);
    }

    private static async Task Exile(TestGame game, Player you, params ICard[] cards)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Zones.MoveCardsToAsync([.. cards.Select(card => new ZoneMove(card, ZoneType.Exile))],
            ResolutionContext.For(you, null, null, chosenTargets: null));
    }
}
