using Majik.TestSupport;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #4156 review (R2) — two refusal layers proved alone in a real game: the
/// free cast an effect makes (cascade, CR 702.85a) and the land play a bot
/// sends (CR 305.1).
/// </summary>
public partial class FactorySpellsInAGameTests
{
    /// <summary>TurnDriver skips a refused spell before the free cast begins. Cascade explains the
    /// refusal and puts the card on the bottom with the rest (CR 702.85a).</summary>
    [Fact]
    public async Task Cascade_IntoACardTheEngineRefuses_SkipsIt_AtTheFreeCast()
    {
        var candidates = Repo.SearchWithRules()
            .Where(card => card.Layout == "normal" && card.Cmc is 1 or 2
                && (LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")))
            .Select(card => card.Name).Order(StringComparer.Ordinal);
        var refused = CardPlayability.RefusedIn(candidates, Repo).FirstOrDefault()?.Name;
        Assert.True(refused is not null, "Cascade needs an instant or sorcery of mana value 1 or 2 the deck gate refuses.");
        var alice = new Seat
        {
            Hand = ["Violent Outburst"],
            LibraryTop = ["Mountain", refused, "Lightning Bolt"],
            Lands = [CardSubtype.Mountain, CardSubtype.Forest, CardSubtype.Mountain],
        };
        var bob = new Seat();
        var t = Build(alice, bob, playersGame: true);
        var skipped = t.Find(t.Alice, refused, ZoneType.Library)!;
        var bolt = t.Find(t.Alice, "Lightning Bolt", ZoneType.Library)!;

        await Play(t, alice, bob, 1, 0, new Step(true, "Violent Outburst", () => true));

        t.Cast.Should().Contain("Violent Outburst");
        t.Cast.Should().NotContain(refused, "the engine refuses it, by any way to cast (#4156)");
        skipped.Zone.Should().Be(ZoneType.Library, "a card cascade did not cast goes to the bottom (CR 702.85a)");
        Bottom(t.Alice, 2).Should().Equal(refused, "Mountain");
        t.Alice.Zones.Exile.Count.Should().Be(0);
        bolt.Zone.Should().Be(ZoneType.Library, "cascade stopped at the first nonland card with a lesser mana value");
        t.Prompts.Should().Contain(p => p.Contains("notice:") && p.Contains(refused),
            "the caster is told why the exiled spell could not be cast");
    }

    /// <summary>A bot that sends a land play of Arena (a vanilla shell the
    /// engine refuses) whenever it has priority with Arena in hand, around the
    /// offer, so PriorityLoop's land-play check is the only layer. Arena is
    /// never put onto the battlefield, the bot still plays its other lands, and
    /// the game goes on (the refused play does not stall the loop).</summary>
    [Fact]
    public async Task ABotLandPlay_OfALandTheEngineRefuses_IsRejectedByThePriorityLoop()
    {
        // A keepable hand for the bot (lands and spells), so it does not mulligan Arena away.
        var filler = 0;
        var bob = new Seat
        {
            Hand = ["Arena", "Mountain"],
            Filler = () => DeckCardShellBuilder.Build(Repo.GetByName(filler++ % 2 == 0 ? "Grizzly Bears" : "Forest")!),
        };
        var alice = new Seat();
        var t = Build(alice, bob);
        var sent = new List<string>();
        t.Facade.ReplaceBobAgent(ArenaFirstBot.Create(t.Bob, sent));
        var arena = t.Find(t.Bob, "Arena", ZoneType.Hand)!;

        await Play(t, alice, bob, 3, 1);

        lock (sent) sent.Should().NotBeEmpty("the bot sent the land play around the offer");
        arena.Zone.Should().NotBe(ZoneType.Battlefield, "Arena is not implemented, so it is not played (CR 305.1, #4156)");
        t.Bob.Zones.Battlefield.GetCards().Should().Contain(c => c.HasType(CardType.Land), "control: the bot plays a land it may; the game went on");
    }

    /// <summary>The heuristic bot, except that it first sends a land play of
    /// Arena (at most three times, so the game moves on).</summary>
    public class ArenaFirstBot : System.Reflection.DispatchProxy
    {
        public Majik.Core.Players.Agents.IPlayerAgent Inner { get; set; } = null!;
        public Player Me { get; set; } = null!;
        public List<string> Sent { get; set; } = null!;

        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(Majik.Core.Players.Agents.IPlayerAgent.ChoosePriorityActionAsync)
                && Me.Zones.Hand.GetCards().FirstOrDefault(c => c.Name == "Arena") is { } arena)
            {
                lock (Sent)
                {
                    if (Sent.Count < 3)
                    {
                        Sent.Add(arena.Name);
                        return Task.FromResult<Majik.Core.Players.Agents.PriorityAction>(
                            new Majik.Core.Players.Agents.PriorityAction.PlayLand(arena));
                    }
                }
            }
            try
            {
                return method.Invoke(Inner, args);
            }
            catch (System.Reflection.TargetInvocationException e) when (e.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }

        public static Majik.Core.Players.Agents.IPlayerAgent Create(Player me, List<string> sent)
        {
            var bot = new Majik.Core.Players.Agents.HeuristicBotAgent();
            var proxy = SeatProxies.Over<ArenaFirstBot>(bot);
            var o = (ArenaFirstBot)(object)proxy;
            o.Inner = bot;
            o.Me = me;
            o.Sent = sent;
            return proxy;
        }
    }
}
