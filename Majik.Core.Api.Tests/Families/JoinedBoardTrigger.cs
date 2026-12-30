using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Fires a joined board instruction through the event named by its printed trigger.</summary>
internal sealed partial class JoinedBoardTrigger
{
    [GeneratedRegex(@"^When (?:(?:this creature|this artifact|this permanent|~) enters), |^Whenever (?:you cast a noncreature spell|a land you control enters), ")]
    private static partial Regex Head();

    private readonly Match _head;
    private readonly JoinedBoardLine _line;

    private JoinedBoardTrigger(Match head, JoinedBoardLine line) => (_head, _line) = (head, line);

    internal static JoinedBoardTrigger? Read(string words) =>
        Head().Match(words) is { Success: true } head && JoinedBoardLine.Read(words[head.Length..]) is { } line
            ? new JoinedBoardTrigger(head, line) : null;

    internal async Task Play(TestGame game, Player you, Func<Permanent> place, Func<Permanent> enter, bool sourceLeaves = false)
    {
        var entry = _head.Value.StartsWith("When ", StringComparison.Ordinal);
        var source = entry ? null : place();
        game.SetTurn(you);
        var scene = await _line.Arrange(game, you, () => sourceLeaves ? null : source);
        scene.Queue();
        if (entry) source = enter();
        else if (_head.Value.StartsWith("Whenever a land", StringComparison.Ordinal)) await game.EnterAsync(you, "Forest");
        else await ScenarioKit.Cast(game, you, "Dark Ritual", "B");
        if (sourceLeaves) ScenarioKit.Leave(game, source!, ZoneType.Exile);
        await game.ResolveAsync();
        scene.Check();
    }
}
