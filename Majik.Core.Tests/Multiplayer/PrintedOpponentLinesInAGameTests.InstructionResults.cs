using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed partial class PrintedOpponentLinesInAGameTests
{
    [GeneratedRegex(@"^(?:(?<event>When .+ dies|When this creature enters|At the beginning of your upkeep|Inspired — Whenever this creature becomes untapped|Heroic — Whenever you cast a spell that targets this creature), |(?<cost>\{2\}\{B\}|\{1\}, \{T\}, Sacrifice a creature named (?<sacrifice>[^:]+)): )?[Ee]ach opponent loses (?:(?<loss>\d+) life|two times X life|life equal to the number of Vampires you control)\. You gain life equal to the life lost this way\.$")]
    private static partial Regex CommittedLoss();

    public static IEnumerable<(string Card, int Number, OpponentWordings Wordings)> CommittedLosses() => Read(CommittedLoss());

    [Theory]
    [ThreeSeatPrintedLines(nameof(CommittedLosses))]
    public async Task BothOpponentsContributeTheirLossToOneGain(string name, int number)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var words = CommittedLoss().Match(PrintedLines.Of(card).Single(line => line.Number == number).Text);
        Assert.True(words.Success);
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        game.SetTurn(you, turn: 2);
        var changes = game.Record<LifeChangedEvent>();
        var expected = words.Groups["loss"].Success
            ? int.Parse(words.Groups["loss"].Value, CultureInfo.InvariantCulture) : 4;

        switch (words.Groups["event"].Value)
        {
            case "When this creature enters":
                game.Place(you, "Vampire Nighthawk");
                game.Place(game.Carol, "Vampire Nighthawk");
                await game.EnterAsync(you, name);
                expected = 2;
                break;
            case "At the beginning of your upkeep":
                game.Place(you, name);
                await game.BeginStepAsync(StepStateType.Upkeep);
                break;
            case "Inspired — Whenever this creature becomes untapped":
                var untaps = (Permanent)game.Place(you, name);
                using (game.Game.EnterScope())
                {
                    Assert.True(Fx.Tap(untaps, you));
                    Assert.True(Fx.Untap(untaps));
                }
                break;
            case "Heroic — Whenever you cast a spell that targets this creature":
                var hero = game.Place(you, name);
                var pump = game.Place(you, "Giant Growth", ZoneType.Hand);
                game.AddMana(you, "G");
                Assert.True(await game.CastAsync(you, pump, hero));
                break;
            case not "":
                game.Leave(game.Place(you, name), ZoneType.Graveyard);
                break;
            default:
                if (words.Groups["cost"] is { Success: true } cost)
                {
                    var source = (Permanent)game.Place(you, name);
                    var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(), activation =>
                        activation.Definition is ActivatedAbilityDef { Effect: EffectDef.Instructions });
                    if (words.Groups["sacrifice"] is { Success: true } named)
                        game.Script(you).QueueFromBattlefield(game.Place(you, named.Value));
                    game.AddMana(you, cost.Value.StartsWith("{1}", StringComparison.Ordinal) ? "1" : "2B");
                    Assert.True(await game.ActivateAsync(you, ability));
                }
                else
                {
                    var spell = game.Place(you, name, ZoneType.Hand);
                    var mana = card.ManaCost!;
                    if (mana.StartsWith("{X}", StringComparison.Ordinal))
                    {
                        game.Script(you).QueueX(2);
                        mana = "{2}" + mana[3..];
                    }
                    game.AddMana(you, mana);
                    Assert.True(await game.CastAsync(you, spell));
                }
                break;
        }

        await game.ResolveAsync();

        Assert.Equal(20 - expected, game.Bob.LifeTotal);
        Assert.Equal(20 - expected, game.Carol.LifeTotal);
        var gain = Assert.Single(changes.Where(change => change.Player == you));
        Assert.Equal(2 * expected, gain.NewLife - gain.PreviousLife);
        Assert.Same(gain, changes[^1]);
    }
}
