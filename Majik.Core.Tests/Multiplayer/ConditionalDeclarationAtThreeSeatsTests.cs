using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ConditionalDeclarationAtThreeSeatsTests
{
    public static IEnumerable<(string Card, int Number, OpponentWordings Wordings)> Declarations() =>
        from name in GeneratedCardInventory.Names
        let row = EmbeddedCardRepository.Shared.GetByName(name)!
        from line in PrintedLines.Of(row)
        where line.Number > 0 && !line.IsModal && IsDeclaration(line.Text)
        select (name, line.Number, OpponentWordings.DefendingPlayer);

    private static bool IsDeclaration(string line) =>
        line.EndsWith(" than defending player.", StringComparison.Ordinal) && line.Contains(" can't attack unless you control more ", StringComparison.Ordinal)
        || line.Contains(" can't be blocked", StringComparison.Ordinal) && line.Contains(" defending player controls ", StringComparison.Ordinal);

    [Theory]
    [ThreeSeatPrintedLines(nameof(Declarations))]
    public void TheConditionIsAboutThePlayerInTheProposedDeclaration(string name, int number)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var text = PrintedLines.Of(row).Single(line => line.Number == number).Text;
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, name);
        if (text.Contains(" than defending player.", StringComparison.Ordinal))
        {
            var lands = text.Contains("more lands", StringComparison.Ordinal);
            var permanent = lands ? "Forest" : "Grizzly Bears";
            if (lands) game.Place(game.Alice, permanent);
            var first = (Permanent)game.Place(game.Carol, permanent);
            var second = (Permanent)game.Place(game.Carol, permanent);
            var effects = game.Services.Effects;
            var request = new AttackRequest(game.Alice, CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, effects),
                game.Players, effects, game.Services.AttackRestrictions);
            Assert.Equal([game.Bob], request.DefendersFor(source));
            Assert.Null(request.Check(new CombatPlan([new(source, game.Bob)])));
            Assert.NotNull(request.Check(new CombatPlan([new(source, game.Carol)])));
            var phase = new PhasedStatus(game.Carol.Id);
            first.SetPhasedStatus(phase);
            second.SetPhasedStatus(phase);
            Assert.Equal([game.Bob, game.Carol], request.DefendersFor(source));
            second.SetPhasedStatus(null);
            Assert.Equal([game.Bob], request.DefendersFor(source));
            return;
        }

        var attacker = text.StartsWith("Each creature you control ", StringComparison.Ordinal)
            ? (Permanent)game.Place(game.Alice, "Hill Giant") : source;
        var bob = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var carol = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var controlsMost = text.Contains("the most creatures", StringComparison.Ordinal);
        var sharesType = text.Contains("that share a creature type", StringComparison.Ordinal);
        if (controlsMost)
        {
            game.Place(game.Alice, "Grizzly Bears");
            game.Place(game.Alice, "Grizzly Bears");
        }
        Assert.Equal(!sharesType, MayBlock(game.Bob, bob));
        Assert.Equal(!sharesType, MayBlock(game.Carol, carol));

        var enabler = text[(text.IndexOf("defending player controls ", StringComparison.Ordinal)
            + "defending player controls ".Length)..] switch
        {
            "an artifact." => "Mind Stone",
            "an enchantment." => "Glorious Anthem",
            "an untapped land." => "Forest",
            "an artifact land." => "Darksteel Citadel",
            "a snow land." => "Snow-Covered Forest",
            "the most creatures or is tied for the most." or "three or more creatures that share a creature type." => "Grizzly Bears",
            _ => throw new InvalidOperationException(text),
        };
        var witness = (Permanent)game.Place(game.Bob, enabler);
        if (controlsMost || sharesType)
        {
            Assert.Equal(!sharesType, MayBlock(game.Bob, bob));
            if (sharesType) witness = (Permanent)game.Place(game.Bob, "Changeling Outcast");
            else witness = (Permanent)game.Place(game.Bob, enabler);
        }
        Assert.Equal(sharesType, MayBlock(game.Bob, bob));
        Assert.Equal(!sharesType, MayBlock(game.Carol, carol));
        if (sharesType)
        {
            var losesTypes = TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(witness);
            game.Services.Effects.Register(losesTypes);
            Assert.False(MayBlock(game.Bob, bob));
            game.Services.Effects.Unregister(losesTypes);
            Assert.True(MayBlock(game.Bob, bob));
        }

        if (enabler == "Snow-Covered Forest")
            Assert.True(MayBlock(game.Bob, (Permanent)game.Place(game.Bob, "Llanowar Elves")));
        game.Leave(witness, ZoneType.Graveyard);
        Assert.Equal(!sharesType, MayBlock(game.Bob, bob));

        bool MayBlock(Player defender, Permanent blocker)
        {
            LiveAttack.End(game.Alice);
            LiveAttack.Declare(game.Alice, defender, attacker);
            var effects = game.Services.Effects;
            var blockers = CombatDeclarationRules.EligibleBlockers(defender, effects);
            var request = new BlockRequest(defender, [attacker], blockers, effects, game.Services.AttackRestrictions);
            var offer = CombatDeclarationRules.LegalBlocks([attacker], blockers, effects);
            var legal = offer.TryGetValue(blocker, out var attackers) && attackers.Contains(attacker);
            Assert.Equal(legal, request.Check(new BlockPlan([new(blocker, attacker)])) is null);
            return legal;
        }
    }
}
