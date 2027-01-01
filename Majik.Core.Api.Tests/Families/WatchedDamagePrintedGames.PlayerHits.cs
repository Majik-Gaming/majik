using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WatchedDamagePrintedGames
{
    internal static async Task<bool?> AskedAfterPlayerHit(CardEntity card, string line)
    {
        if (NamedCardFactory.DeclaredDefinitionOf(card.Name) is null
            || new TriggeredLineFamily().Read(card, line) is not { } reading
            || TriggeredLineFamily.FrameOn(card, reading) is not
                { When: TriggerDef.WatchedDamage { By.Kind: DamageSubjectKind.Self, To.Kind: DamageSubjectKind.Player } } ability)
            return null;

        var words = PrintedHit(TriggeredLineProof.Line(reading), ability);
        if (!words.Optional) return null;
        using var game = Table.New(deck: Library);
        var source = (Permanent)game.Game.CreateCard(game.Alice, card.Name);
        // The printed game asserts a yes/no or supplies the chosen card through the optional hand prompt.
        await Play(game, source, ability, words, Miss.None);
        return true;
    }

    [Fact]
    public async Task AnOtterPingDuringCombatDrawsBeforeCombatDamage()
    {
        using var game = Table.New(deck: Library);
        var row = EmbeddedCardRepository.Shared.GetByName("Thieving Otter")!;
        var definition = DefinitionGenerator.Generate(row).Card?.Definition
            ?? CardDefinition.Creature(row.Name, row.ManaCost!, 2, 2).Build();
        var otter = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        otter.ClearSummoningSickness();
        game.Place(game.Alice, "Coastal Piracy");
        var study = game.Place(game.Alice, "Hermetic Study", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{U}");
        Assert.True(await game.CastAsync(game.Alice, study, otter));
        await game.ResolveAsync();
        Assert.Same(otter, ((Permanent)study).AttachedTo);

        game.SetTurn(game.Alice, StepStateType.DeclareBlockers);
        var before = game.Alice.Zones.Hand.CardsView.Count;
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(otter.Abilities.OfType<ActivatedAbility>()), game.Bob));
        await game.ResolveAsync();

        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Equal(before + 1, game.Alice.Zones.Hand.CardsView.Count);
    }

    private static Action<int>? WatchPlayerInstruction(TestGame game, Permanent source, object recipient, HitWords hit, bool declined)
    {
        var you = source.Controller!;
        var text = hit.Instruction;
        var player = recipient as Player ?? game.Players.First(seat => seat != you);
        if (text.StartsWith("that player gets ", StringComparison.Ordinal) && text.Contains("poison counter", StringComparison.Ordinal))
        {
            var before = game.Players.ToDictionary(seat => seat, seat => seat.PoisonCounters);
            var number = text.Split(' ')[3];
            return amount => Assert.All(game.Players, seat =>
                Assert.Equal(before[seat] + (seat == player ? Count(number, amount) : 0), seat.PoisonCounters));
        }
        if (text is "that player discards their hand." ||
            text.StartsWith("that player discards all the cards in their hand", StringComparison.Ordinal))
        {
            var held = Enumerable.Range(0, 5).Select(_ => game.Place(player, "Island", ZoneType.Hand)).ToArray();
            var redraws = text.Contains("draws", StringComparison.Ordinal);
            var before = player.Zones.Library.Count;
            return amount =>
            {
                Assert.All(held, card => Assert.Equal(amount > 0 ? ZoneType.Graveyard : ZoneType.Hand, card.Zone));
                Assert.Equal(before - (amount > 0 && redraws ? held.Length : 0), player.Zones.Library.Count);
                Assert.Equal(amount > 0 && !redraws ? 0 : held.Length, player.Zones.Hand.Count);
            };
        }
        if (text.Contains("discard", StringComparison.Ordinal) &&
            (text.Contains(" draw", StringComparison.Ordinal) || text.StartsWith("draw", StringComparison.Ordinal)
                || text.StartsWith("you draw", StringComparison.Ordinal) || text.StartsWith("that opponent ", StringComparison.Ordinal)
                || text.StartsWith("that player discards a card", StringComparison.Ordinal)))
        {
            var drawing = text.StartsWith("that player ", StringComparison.Ordinal) ? player : you;
            var discarding = text.Contains("that opponent discards", StringComparison.Ordinal)
                || text.StartsWith("that player ", StringComparison.Ordinal) ? player : you;
            var discard = game.Place(discarding, "Island", ZoneType.Hand);
            if (!text.Contains("at random", StringComparison.Ordinal)) game.Script(discarding).QueueFromHand(discard);
            var draws = text.Contains("draw a card", StringComparison.Ordinal)
                || text.Contains("draws a card", StringComparison.Ordinal);
            var before = drawing.Zones.Library.Count;
            return amount =>
            {
                Assert.Equal(amount > 0 ? ZoneType.Graveyard : ZoneType.Hand, discard.Zone);
                Assert.Equal(before - (draws && amount > 0 ? 1 : 0), drawing.Zones.Library.Count);
            };
        }
        if (text.StartsWith("target player draws ", StringComparison.Ordinal))
        {
            var chosen = game.Players.Count > 2 ? game.Players.First(seat => seat != you && seat != recipient) : you;
            var lengths = game.Players.ToDictionary(seat => seat, seat => seat.Zones.Hand.Count);
            game.Script(you).QueueTargets([chosen]);
            return amount => Assert.All(game.Players, seat =>
                Assert.Equal(lengths[seat] + (seat == chosen ? Count(text.Split(' ')[3], amount) : 0), seat.Zones.Hand.Count));
        }
        if (text == "sacrifice a land.")
        {
            var land = game.Place(you, "Forest");
            game.Script(you).QueueFromBattlefield(land);
            return amount => Assert.Equal(amount > 0 ? ZoneType.Graveyard : ZoneType.Battlefield, land.Zone);
        }
        if (text.Contains("put a Goblin ", StringComparison.Ordinal))
        {
            var creatureOnly = text.Contains("Goblin creature", StringComparison.Ordinal);
            var card = game.Place(you, creatureOnly ? "Goblin Piker" : "Boggart Shenanigans", ZoneType.Hand);
            var kindred = creatureOnly ? game.Place(you, "Boggart Shenanigans", ZoneType.Hand) : null;
            game.Script(you).QueueFromHand(options =>
            {
                Assert.Contains(card, options);
                if (kindred is not null) Assert.DoesNotContain(kindred, options);
                return declined ? null : card;
            });
            return amount => Assert.Equal(amount > 0 ? ZoneType.Battlefield : ZoneType.Hand, card.Zone);
        }
        if (QualifiedLibrarySearchObserver.Reads(text))
        {
            var observer = new QualifiedLibrarySearchObserver(text);
            observer.Arrange(game, you, resolutions: 1);
            var watch = observer.Watch(game, you);
            return amount => watch(amount > 0 ? 1 : 0);
        }
        if (text.EndsWith(" explores.", StringComparison.Ordinal))
        {
            var before = you.Zones.Hand.Count;
            return amount => Assert.Equal(before + (amount > 0 ? 1 : 0), you.Zones.Hand.Count);
        }
        if (text.Contains("target card from your graveyard", StringComparison.Ordinal))
        {
            var card = game.Place(you, "Forest", ZoneType.Graveyard);
            game.Script(you).QueueTargets([card]);
            return amount => Assert.Equal(amount > 0 ? ZoneType.Hand : ZoneType.Graveyard, card.Zone);
        }

        var target = Regex.Match(text, @"^(?:you may )?(return|destroy|tap) target (creature|enchantment|land) that player controls");
        if (!target.Success) return null;
        var name = target.Groups[2].Value switch { "land" => "Forest", "enchantment" => "Coastal Piracy", _ => "Grizzly Bears" };
        var desired = (Permanent)game.Place(player, name);
        var ineligible = game.Place(game.Players.First(seat => seat != player), name);
        var promptCount = game.Script(you).TargetRequestsSeen.Count;
        game.Script(you).QueueTargets([desired]);
        return amount =>
        {
            var legal = game.Script(you).TargetRequestsSeen.Skip(promptCount).ToArray();
            if (amount > 0 || declined)
            {
                var prompt = Assert.Single(legal);
                Assert.Contains(desired, prompt.LegalCandidates);
                Assert.DoesNotContain(ineligible, prompt.LegalCandidates);
            }
            else Assert.Empty(legal);
            switch (target.Groups[1].Value)
            {
                case "destroy":
                    Assert.Equal(amount > 0 ? ZoneType.Graveyard : ZoneType.Battlefield, desired.Zone);
                    break;
                case "return":
                    Assert.Equal(amount > 0 ? ZoneType.Hand : ZoneType.Battlefield, desired.Zone);
                    break;
                case "tap":
                    Assert.Equal(amount > 0, desired.IsTapped);
                    Assert.Equal(amount > 0, UntapStepRestrictions.ShouldSkipUntap(desired, player));
                    break;
            }
        };
    }
}
