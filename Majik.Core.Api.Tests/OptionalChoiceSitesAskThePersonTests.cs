using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.CardData.Factories;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #4134 — "you may" sites that no real game reaches today (a build-time agent), checked at the site with a person's seat
/// (<see cref="RemoteAgent"/>): the person is asked, the prompt is named after
/// the card, and the answer is honoured.
/// </summary>
public class OptionalChoiceSitesAskThePersonTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    /// <summary>
    /// Starts <paramref name="act"/> on the test's own flow, answers the
    /// person's prompt and returns the prompt's card name. The remote seat
    /// raises its prompt before it first yields, so there is nothing to wait
    /// for: no thread hop and no clock (#4395: a 10 s wait for a pool thread
    /// ran out in a loaded full run).
    /// </summary>
    private static async Task<string?> AnswerAsync(RemoteAgent remote, Func<Task> act, bool answer, Player who)
    {
        var run = act();
        remote.HasPending.Should().BeTrue("the person is asked");
        var source = remote.PendingPayload!.YesNoView!.SourceCardName;
        remote.Submit(new ChooseYesNoCommand(answer) { PlayerId = who.Id });
        await run;
        return source;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Squee_UpkeepReturn_AsksThePerson(bool yes)
    {
        var remote = new RemoteAgent(_alice);
        var squee = SqueeGoblinNabobFactory.Create(_alice, zoneService: null, triggers: null, agent: remote);
        _game.Place(_alice, squee, ZoneType.Graveyard);
        // A real game builds the card through DeckCardBuilder, which binds the
        // printed "you may" as the trigger's optional prompt (#4141).
        Majik.Core.CardData.OptionalTriggerBinder.Bind(squee, new Majik.Core.CardData.EmbeddedCardRepository().GetByName(squee.Name)!.OracleText);
        var trigger = squee.Abilities.OfType<TriggeredAbility>().Single();

        // #4141 — the "you may" is the trigger's own optional prompt (CR 603.5),
        // asked once as the trigger resolves; the body no longer asks.
        trigger.OptionalPrompt.Should().NotBeNull();
        var source = await AnswerAsync(remote, () => trigger.ResolveAsync(remote, null).AsTask(), yes, _alice);

        source.Should().Be("Squee, Goblin Nabob");
        squee.Zone.Should().Be(yes ? ZoneType.Hand : ZoneType.Graveyard);
    }
}
