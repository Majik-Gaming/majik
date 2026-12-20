using Majik.Bot.Search;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

public sealed class RestrictedActivationOfferTests
{
    [Theory]
    [InlineData("during your turn", true)]
    [InlineData("as a sorcery", false)]
    public async Task TheBotNeverGetsTheActivationOutsideItsWindowOrAfterItsUse(string window, bool combat)
    {
        using var game = new TestGame(carol: new TestSeat());
        var line = $"{{1}}: Creatures you control get +7/+7 until end of turn. Activate only {window} and only once each turn.";
        foreach (var seat in game.Players)
        {
            var source = game.Place(seat, "Grizzly Bears");
            var frame = Assert.IsType<ActivatedAbilityDef>(Grammar.Engine.ReadLine<ActivatedAbilityDef>(line,
                new CardEntity { Name = source.Name, TypeLine = "Creature", OracleText = line }, out _));
            var ability = frame.Bind(source, seat, line);
            source.AddAbility(ability);
            game.AddMana(seat, "2");
            foreach (var active in game.Players)
            foreach (var step in Enum.GetValues<StepStateType>().Where(step => step is not StepStateType.Untap and not StepStateType.Cleanup))
            {
                game.SetTurn(active, step);
                Assert.Equal(active == seat && (combat || step.IsMain()), Offered());
            }

            game.SetTurn(seat);
            Assert.True(await game.ActivateAsync(seat, ability));
            await game.ResolveAsync();
            Assert.False(Offered());

            bool Offered() => LegalActionEnumerator.ForPriority(game.Context(seat), seat)
                .OfType<PriorityAction.ActivateAbility>().Any(a => a.Ability.Id == ability.Id);
        }
    }
}
