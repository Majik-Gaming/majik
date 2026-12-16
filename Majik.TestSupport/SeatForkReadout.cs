using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.TestSupport;

/// <summary>
/// Everything that can be read from a seat's fork, as text: every field of every object reachable
/// from it, immutable values included, which <see cref="GameGraph.Describe"/> only names. Every value is
/// written as it is: ids, move counts, timestamps, the fork's clock and how many ids it has handed out.
/// None of them is ranked or renumbered here, because whatever a fork holds its reader can compare with
/// another: two forks read the same only when they are the same. Left out are the card pool, which every
/// game shares, and what a mana cost, shared by every game, has worked out about itself.
/// </summary>
public static class SeatForkReadout
{
    /// <summary>The fork a seat gets of <paramref name="game"/> as it is, and a fork of that fork; the refusal where
    /// there is none.</summary>
    /// <param name="assigned">The print given to each card the seat cannot see.</param>
    public static string OfAFork(TestGame game, int viewer, Func<ICard, string> assigned, out SeatForkRefusal refusal)
    {
        if (!GameBuilder.TryBuildSeatCopy(game.Players, Plan(game.Game, viewer, assigned), out var copy, out refusal, game.Services.Stack))
            return refusal.ToString();
        var (fork, state) = copy!.Value;
        if (!GameBuilder.TryBuildSeatCopy(fork.Players, Plan(fork, viewer, assigned), out var child, out var again, fork.Services.Stack))
            throw new InvalidOperationException($"The fork cannot be forked: {again}.");
        return Of(fork, state) + "\n=== child" + Of(child!.Value.Game, child.Value.State);
    }

    /// <summary>Every card the seat cannot see, with the print it is given.</summary>
    public static SeatForkPlan Plan(Game game, int viewer, Func<ICard, string> assigned)
    {
        // CR 401.2 — whether the top card of a library is revealed is read in the game's scope.
        using var scope = game.EnterScope();
        return new(game.Players[viewer], game.Players
            .SelectMany(p => Enum.GetValues<ZoneType>().Where(z => z != ZoneType.None).SelectMany(z => p.Zones.GetZone(z).CardsView))
            .Where(card => !SeatCardView.Of(game.Players[viewer], card).MayKnowFace)
            .ToDictionary(card => card, assigned));
    }

    public static string Of(params object[] roots)
    {
        var text = new StringBuilder();
        var seen = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<object>();
        foreach (var root in roots) Value(root);
        while (queue.TryDequeue(out var o))
        {
            text.Append("\n#").Append(seen[o]).Append(' ').Append(o.GetType().Name).Append(':');
            Fields(o);
        }

        return text.ToString();

        void Value(object? v)
        {
            switch (v)
            {
                case null: text.Append("null"); return;
                case Guid id: text.Append(id.ToString("N")); return;
                case string s: text.Append('"').Append(s).Append('"'); return;
                case Timestamp stamp: text.Append('@').Append(stamp.Order); return;
                case DateTime time when time.Year == LogicalClock.Epoch.Year:
                    text.Append('@').Append((time - LogicalClock.Epoch).Ticks);
                    return;
                case MemberInfo or Module or Assembly or Regex or ICardRepository
                    or Pointer or IntPtr or UIntPtr:
                    text.Append(v.GetType().Name);
                    return;
            }
            var t = v.GetType();
            if (t.IsPrimitive || t.IsEnum || v is decimal or DateTime or DateTimeOffset or TimeSpan)
            {
                text.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
                return;
            }
            if (t.IsValueType)
            {
                text.Append(t.Name).Append('(');
                Fields(v);
                text.Append(')');
                return;
            }
            if (!seen.TryGetValue(v, out var at))
            {
                seen.Add(v, at = seen.Count);
                queue.Enqueue(v);
            }
            text.Append('#').Append(at);
        }

        void Fields(object o)
        {
            var t = o.GetType();
            var ofTheRuntime = t.Namespace?.StartsWith("System", StringComparison.Ordinal) == true;
            if (o is Delegate code)
            {
                foreach (var part in code.GetInvocationList())
                {
                    text.Append(' ').Append(part.Method.DeclaringType?.Name).Append('.').Append(part.Method.Name).Append('(');
                    Value(part.Target);
                    text.Append(')');
                }
                return;
            }
            if (t.Name == "ImmutableArray`1" && (bool)t.GetProperty("IsDefault")!.GetValue(o)!) return;
            // By what a collection holds: its buckets are laid out by the hash of an id.
            if (ofTheRuntime && o is IEnumerable items)
            {
                // Preallocating for listeners or replacements that were filtered out is observable.
                if (t.GetProperty("Capacity")?.GetValue(o) is int capacity) text.Append(" capacity=").Append(capacity);
                foreach (var item in items)
                {
                    text.Append(' ');
                    Value(item);
                }
                return;
            }
            // A task or a lock: its insides are the runtime's.
            if (ofTheRuntime && !t.IsValueType && t.Name is not "StrongBox`1" && !t.Name.StartsWith("Tuple`", StringComparison.Ordinal)) return;
            for (var c = t; c is not null && c != typeof(object); c = c.BaseType)
                foreach (var field in c.GetFields(BindingFlags.Instance | BindingFlags.Public
                    | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.Name == "_hybridResolutions") continue;
                    text.Append(' ').Append(field.Name).Append('=');
                    Value(field.GetValue(o));
                }
        }
    }

    /// <summary>The first lines in which two readouts differ; empty when they are the same.</summary>
    public static string Difference(string one, string other)
    {
        var (a, b) = (one.Split('\n'), other.Split('\n'));
        var different = new StringBuilder();
        var found = 0;
        for (var i = 0; i < Math.Max(a.Length, b.Length) && found < 6; i++)
        {
            var (x, y) = (i < a.Length ? a[i] : "", i < b.Length ? b[i] : "");
            if (x == y) continue;
            found++;
            // The field that holds the object, then the part of it that differs.
            var mark = "=" + x.Split(' ')[0] + " ";
            if (x.Length > 0 && Array.Find(a, line => line.Contains(mark, StringComparison.Ordinal)) is { } holder)
            {
                var end = holder.IndexOf(mark, StringComparison.Ordinal);
                var start = holder.LastIndexOf(' ', end);
                different.Append(holder.Split(':')[0]).Append(holder.AsSpan(start, end - start)).Append(" = ");
            }
            var at = x.Zip(y).TakeWhile(pair => pair.First == pair.Second).Count();
            different.Append(x.Split(':')[0]).Append(" ...").Append(Around(x, at)).Append("\n   vs ...").Append(Around(y, at)).Append('\n');
        }
        return different.ToString();

        static string Around(string line, int at)
        {
            var from = Math.Min(line.Length, Math.Max(0, at - 160));
            return line.Substring(from, Math.Min(260, line.Length - from));
        }
    }
}
