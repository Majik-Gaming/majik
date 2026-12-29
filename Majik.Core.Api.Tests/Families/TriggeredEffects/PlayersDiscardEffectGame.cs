using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PlayersDiscardEffectGame : TriggeredEffectGame
{
    internal override string Id => "players-discard";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", "each opponent discards a card");

    // The new family proves the shared instruction. A legacy factory still needs its own game for its own discard.
    internal static bool PlaysLine(CardEntity card, PrintedLine line) =>
        !line.RecordText.Contains(" discard", StringComparison.Ordinal) || !EmbeddedCardRepository.HasFactory(card.Name)
        || NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        || Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line.RecordText, card, out _)?.Effect is not EffectDef.PlayersDiscard;

    internal override TriggeredWords? Read(string trigger, string effect) =>
        DiscardInstructionGame.Read(effect) is not null
            ? new(trigger, "~", 0, 0, [], null, 0, [])
            {
                Own = this, OwnWords = effect, Optional = effect.StartsWith("you may ", StringComparison.Ordinal),
            }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        DiscardInstructionGame.FillHands(game);
        if (DiscardInstructionGame.Read(words.OwnWords!) is not { Targets: true }) return;
        for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([InstructionGame.Opponent(game, you)]);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var read = DiscardInstructionGame.Read(words.OwnWords!)!;
        var recipient = !read.NamesPlayer ? InstructionGame.Opponent(game, you)
            : words.Trigger.StartsWith("At the beginning of each ", StringComparison.Ordinal)
                ? game.Context(you).ActivePlayer : Table.Of(game).Foe;
        for (var i = 0; i < game.Players.Count; i++)
        {
            var before = was[i].Hand.Count;
            var lost = read.Names(game.Players[i], you, recipient) ? Math.Min(before, firings * (long)read.Count) : 0;
            Assert.Equal(before - lost, now[i].Hand.Count);
        }
    }
}
