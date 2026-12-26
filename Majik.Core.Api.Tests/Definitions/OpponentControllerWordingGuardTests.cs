using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.CardData;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

[Trait("Category", "Guard")]
public sealed class OpponentControllerWordingGuardTests
{
    private const string OpposingController = @"\b(?:an opponent controls|your opponents control|opponents['’] creatures)\b";
    private const string DifferentController = @"\byou (?:don't|do not) control\b";
    private const string NegatedControllerTerm = @"\bNot \{[^{}]*\bA = ControlledByYou \{";

    [Fact]
    public void PrintedControllerWordsAgreeWithTheDefinitionsAndTargetPools()
    {
        Assert.Matches(NegatedControllerTerm, ObjectFilter.OpponentControls.ToString());
        using var game = new TestGame(carol: new(), dave: new(), playersGame: true,
            seatTeams: ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1));
        foreach (var player in game.Players)
            foreach (var name in new[] { "Grizzly Bears", "Ornithopter", "Island", "Mind Stone", "Oblivion Ring" })
                game.Place(player, name);

        var alliedCreature = game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().First();
        Assert.False(SweepDescription.Parse("creatures your opponents control")!.Matches(alliedCreature, game.Alice, null));
        Assert.True(SweepDescription.Parse("creatures you don't control")!.Matches(alliedCreature, game.Alice, null));

        var generated = typeof(CardDefinition).Assembly.GetTypes()
            .Select(DefinitionGenerator.CardOfGenerated).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var resolve = SpellDefinitionResolverFactory.Create(EmbeddedCardRepository.Shared, game.Services)!;
        var failures = new List<string>();
        foreach (var card in AbilityCatalog.Pool())
        {
            var lines = PrintedLines.Of(card).Where(line => line.Number != 0).ToDictionary(line => line.Number);
            var text = string.Join(" ", lines.Values.Select(line => line.Text));
            if (!Reads(OpposingController, text) && !Reads(DifferentController, text)
                && !Reads(@"\b(?:each (?:of your )?opponents?|target opponent)\b", text)) continue;

            if (NamedCardFactory.DeclaredDefinitionOf(card.Name) is { } authored)
                Check(card.Name, text, authored.ToString());

            if (generated.Contains(card.Name))
            {
                var read = DefinitionGenerator.Generate(card).Card;
                if (read is null)
                    failures.Add($"{card.Name}: the definition could not be regenerated.");
                else
                    foreach (var line in read.Lines)
                        Check($"{card.Name} line {line.Line} ({line.Reading.Family})", lines[line.Line].Text,
                            $"{line.Abilities} {line.Spell}");
                continue;
            }

            if (card.IsAnotherPrinting || CardRecords.Judge(card, CardRecords.All.GetValueOrDefault(card.Name)) is not null)
                continue;

            var built = game.Place(game.Alice, card.Name, ZoneType.Hand);
            var targets = built.Abilities.SelectMany(ability => ability switch
            {
                ActivatedAbility activated => activated.TargetRequests,
                TriggeredAbility trigger => trigger.TargetRequests,
                LoyaltyAbility loyalty => loyalty.TargetRequests,
                _ => [],
            });
            if (resolve(built, game.Alice, game.Services.Stack) is { } spell)
                targets = targets.Concat(spell.TargetRequests);
            foreach (var target in targets.OfType<TargetRequest>())
            {
                Check(card.Name, text, target.Description + " " + target.Spec.Filter);
                if (!Reads(OpposingController, target.Description) && !Reads(@"\btarget opponent\b", target.Description))
                    continue;
                if (Reads(DifferentController, target.Description) || Reads(@"\byou control\b", target.Description))
                    continue; // The target offers alternatives that can name the caster's side.
                var includesTeammate = target.CandidatesIn(game.Context(), built)
                    .Any(candidate => candidate is Player player ? player == game.Bob : candidate is ICard c && c.Controller == game.Bob);
                if (includesTeammate)
                    failures.Add($"{card.Name}: {target.Description} offers a teammate.");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));

        void Check(string name, string text, string definition)
        {
            var opponents = Reads(OpposingController, text);
            var nonYou = Reads(DifferentController, text);
            if (opponents && !nonYou
                && (Reads(NegatedControllerTerm, definition) || Reads(DifferentController, definition)))
                failures.Add($"{name}: its opponent wording is implemented as a different controller.");
            if (nonYou && !opponents && Reads(@"\bControlledByAnOpponent \{", definition))
                failures.Add($"{name}: its different-controller wording is implemented as opponent control.");
        }
    }

    private static bool Reads(string pattern, string text) =>
        Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
