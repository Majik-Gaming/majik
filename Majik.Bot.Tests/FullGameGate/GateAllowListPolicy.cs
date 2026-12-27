using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Majik.Bot.Tests.FullGameGate;

/// <summary>An allow-list entry that no longer occurs: which list, its key, its item.</summary>
public sealed record GoneEntry(string List, string Key, int? Issue);

/// <summary>What fails the gate and what is only reported.</summary>
public sealed record AllowListVerdict(IReadOnlyList<string> Failures, IReadOnlyList<string> Warnings);

/// <summary>
/// #4199 — the gate's rule for allow-list entries. Only particular seeded games
/// reach each open defect, so a change in bot play can make it appear or disappear.
/// <list type="bullet">
/// <item>NEW (seen, not listed): fails.</item>
/// <item>GONE (listed, not seen): a warning while its item is open, or when it has
/// no item (a legitimate no-op the games no longer reach). When its item is closed
/// the entry is stale (remove it), and when the item's state cannot be read nobody can
/// tell. Both fail the daily gate on main and warn in a pull request, merge-queue or
/// local run (#6206): an item is closed on the board and not by a pull request, so its
/// state never turns one red.
/// Main pushes also list every GONE entry in the gate summary and artifact
/// (<see cref="WriteGone"/>), so
/// the lists do not go stale unseen.</item>
/// </list>
/// </summary>
public static class GateAllowListPolicy
{
    /// <summary>A file the gate appends one line per warning to, for CI to annotate.</summary>
    public const string WarningsFileVariable = "MAJIK_GATE_WARNINGS";

    /// <summary>A file the gate writes every GONE entry to, for the gate summary and artifact on main.</summary>
    public const string GoneFileVariable = "MAJIK_GATE_GONE";

    /// <summary>
    /// What a closed item, or one whose state cannot be read, does to the run: <c>warn</c> or
    /// <c>fail</c>. In CI the full-game gate step of <c>ci.yml</c> sets <c>warn</c> and the daily
    /// gate sets <c>fail</c>.
    /// </summary>
    public const string ItemStateModeVariable = "MAJIK_GATE_ITEM_STATE";

    /// <summary>
    /// Whether a closed or unreadable item fails the gate. Strict unless told otherwise: only an exact
    /// <c>warn</c> is lenient in CI, so a missing, empty or misspelt value (<c>Warn</c>, <c>1</c>,
    /// <c>true</c>) can never turn the daily staleness check into a pass. A local run, which may have
    /// no network, warns unless it is told <c>fail</c> (#5060, #6206).
    /// </summary>
    public static bool ItemStateFails(string? mode, bool inCi) =>
        mode == "fail" || (inCi && mode != "warn");

    /// <summary><see cref="ItemStateFails"/> for this run. The Project pilot is always strict.</summary>
    internal static bool ItemStateFailsThisRun => GitHubIssueState.Shared.ProjectPilotActive
        || ItemStateFails(Environment.GetEnvironmentVariable(ItemStateModeVariable), GitHubIssueState.InCi);

    /// <param name="isOpen">An item's state: true open, false closed, null unknown. Asked only for GONE entries.</param>
    /// <param name="itemStateFails">True when a closed or unknown state is a failure (<see cref="ItemStateFails"/>).</param>
    /// <param name="whyUnread">What went wrong reading an item, for the diagnostic message.</param>
    public static AllowListVerdict Judge(IEnumerable<string> newEntries, IEnumerable<GoneEntry> gone, Func<int, bool?> isOpen,
        bool itemStateFails = false, Func<int, string?>? whyUnread = null)
    {
        var failures = newEntries.Select(n => $"NEW {n}").ToList();
        var warnings = new List<string>();
        foreach (var g in Ordered(gone))
        {
            var item = g.Issue is { } i ? $"#{i}" : "no item";
            switch (g.Issue is { } issue ? isOpen(issue) : null)
            {
                case false:
                    (itemStateFails ? failures : warnings).Add($"STALE {g.List} {g.Key} ({item} is closed): a stale allow-list entry, not a new fault; it no longer occurs and its item is closed, so remove the entry");
                    break;
                case true:
                    warnings.Add($"GONE {g.List} {g.Key} ({item} is open): not reached by this run's games");
                    break;
                case null when g.Issue is { } unread:
                    var diagnostic = $"UNREADABLE {g.List} {g.Key} ({item}): could not read the item's state from GitHub " +
                        $"({whyUnread?.Invoke(unread) ?? "no reason given"}), so the gate cannot tell whether the entry is stale";
                    if (itemStateFails)
                        failures.Add($"{diagnostic}; re-run the job");
                    else
                        warnings.Add(diagnostic);
                    break;
                case null:
                    warnings.Add($"GONE {g.List} {g.Key} ({item}): not reached by this run's games");
                    break;
            }
        }
        return new AllowListVerdict(failures, warnings);
    }

    private static IEnumerable<GoneEntry> Ordered(IEnumerable<GoneEntry> gone) =>
        gone.OrderBy(g => g.List, StringComparer.Ordinal).ThenBy(g => g.Key, StringComparer.Ordinal);

    /// <summary>
    /// Every GONE entry, one line each (<c>list | key | item</c>), for the summary
    /// and artifact on main. An empty file means the gate found no GONE entries.
    /// </summary>
    public static void WriteGone(IEnumerable<GoneEntry> gone, string? path)
    {
        if (path is not { Length: > 0 }) return;
        File.WriteAllLines(path, Ordered(gone).Select(g => $"{g.List} | {g.Key} | {(g.Issue is { } i ? $"#{i}" : "no item")}"));
    }

    /// <summary>
    /// Report warnings where a pull request shows them: the step summary
    /// (<c>GITHUB_STEP_SUMMARY</c>) and a file CI turns into annotations
    /// (<see cref="WarningsFileVariable"/>). Both are optional.
    /// </summary>
    public static void Publish(IReadOnlyList<string> warnings, string? summaryPath, string? warningsPath)
    {
        if (warnings.Count == 0) return;
        if (summaryPath is { Length: > 0 })
        {
            var sb = new StringBuilder();
            sb.Append("### Full-game gate: allow-list entries not reached (warning)\n\n");
            sb.Append("These entries did not occur in this run. Main pushes report all such entries in the gate summary and artifact. The daily gate on main fails on closed or unreadable issues (#6206).\n\n");
            foreach (var w in warnings) sb.Append("- ").Append(w).Append('\n');
            File.AppendAllText(summaryPath, sb.ToString());
        }
        if (warningsPath is { Length: > 0 })
            File.AppendAllLines(warningsPath, warnings);
    }
}

/// <summary>
/// Reads and caches an item's state for GONE entries and refusal reasons.
/// Project drafts use their exact Project identity. Known unmapped issues can
/// use their GitHub node ID when REST issue access is retired.
/// A transient failure (network, 5xx, rate limit) is retried; when it
/// persists, GitHub is taken as unreachable and nothing more is asked, so an
/// outage cannot run the job into its time limit. A failure is "unknown".
/// </summary>
public sealed partial class GitHubIssueState
{
    private const int PageSize = 100;
    private const string LegacyIssueQuery = """
        query GateIssueState($id: ID!) {
          node(id: $id) {
            __typename
            ... on Issue {
              id
              number
              state
              repository { nameWithOwner visibility }
            }
          }
        }
        """;
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly HttpClient? _projectHttp;
    private readonly string _repository;
    private readonly int _attempts;
    private readonly Action<TimeSpan> _wait;
    private readonly FrozenDictionary<int, ProjectDraftIdentity>? _projectDrafts;
    private readonly ConcurrentDictionary<int, Lazy<bool?>> _cache = new();
    private readonly ConcurrentDictionary<int, string> _problems = new();
    private volatile bool _restIssuesDisabled;
    private string? _issueReadOutage;

    public GitHubIssueState(HttpMessageHandler handler, string repository, string? token, int attempts, Action<TimeSpan> wait)
        : this(handler, repository, token, attempts, wait, projectDrafts: null)
    {
    }

    internal GitHubIssueState(HttpMessageHandler handler, string repository, string? token, int attempts,
        Action<TimeSpan> wait, IReadOnlyDictionary<int, ProjectDraftIdentity>? projectDrafts, HttpClient? projectHttp = null)
    {
        _http = CreateClient(handler, token);
        _projectHttp = projectHttp;
        _repository = repository;
        _attempts = attempts;
        _wait = wait;
        if (repository.Equals(LegacyGateIssues.Repository, StringComparison.OrdinalIgnoreCase))
            _projectDrafts = projectDrafts?.ToFrozenDictionary();
        if (_projectHttp is not null && _projectDrafts is not { Count: > 0 })
            throw new ArgumentException("A Project pilot client requires Project aliases for the engine repository.", nameof(projectDrafts));
    }

    internal static HttpClient CreateClient(HttpMessageHandler handler, string? token)
    {
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("majik-full-game-gate");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        if (token is { Length: > 0 })
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>True in a GitHub Actions job, where transient read failures are retried.</summary>
    public static bool InCi => Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";

    /// <summary>The run's reader. A local run asks once: offline, it should warn at once.</summary>
    public static GitHubIssueState Shared { get; } = CreateShared();

    public bool? IsOpen(int issue) => _projectDrafts?.TryGetValue(issue, out var draft) == true
        ? IsOpen(draft)
        : _cache.GetOrAdd(issue, n => new Lazy<bool?>(() => Read(n))).Value;

    /// <summary>Why <see cref="IsOpen(int)"/> said "unknown" for an item.</summary>
    public string? ProblemWith(int issue) => _projectDrafts?.TryGetValue(issue, out var draft) == true
        ? ProblemWith(draft)
        : _problems.GetValueOrDefault(issue);

    /// <summary>
    /// Learns every open item from the REST listing when available, one page per
    /// hundred. Items missing from the listing are looked up individually.
    /// </summary>
    public void ReadOpenItems()
    {
        // The pilot asks for each unmapped issue separately. A bulk listing would also read mapped legacy issues.
        if (ProjectPilotActive) return;
        for (var page = 1; ; page++)
        {
            if (GetRest($"issues?state=open&per_page={PageSize}&page={page}", out _, out _) is not { } body) return;
            using var doc = JsonDocument.Parse(body);
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var number = item.GetProperty("number").GetInt32();
                if (_projectDrafts?.ContainsKey(number) != true)
                    _cache[number] = new Lazy<bool?>(() => true);
            }
            if (doc.RootElement.GetArrayLength() < PageSize) return;
        }
    }

    private bool? Read(int issue)
    {
        if (GetRest($"issues/{issue}", out var useLegacy, out var problem) is { } body)
        {
            using var doc = JsonDocument.Parse(body);
            switch (StringProperty(doc.RootElement, "state"))
            {
                case "open": return true;
                case "closed": return false;
            }
            problem = "the REST answer has no recognized issue state";
        }
        else if (useLegacy && ReadLegacy(issue, out problem) is { } state) return state;

        _problems[issue] = problem ?? "unknown";
        return null;
    }

    private string? GetRest(string path, out bool useLegacy, out string? problem)
    {
        useLegacy = _restIssuesDisabled;
        if (useLegacy)
        {
            problem = "HTTP 410 Gone";
            return null;
        }

        var url = $"https://api.github.com/repos/{_repository}/{path}";
        var body = Send(() => new HttpRequestMessage(HttpMethod.Get, url), ref _issueReadOutage, out var status, out problem);
        if (status == HttpStatusCode.Gone && _repository.Equals(LegacyGateIssues.Repository, StringComparison.OrdinalIgnoreCase))
            useLegacy = _restIssuesDisabled = true;
        return body;
    }

    private bool? ReadLegacy(int issue, out string? problem)
    {
        if (!LegacyGateIssues.NodeIds.TryGetValue(issue, out var nodeId))
        {
            problem = "REST issues are disabled and no legacy issue ID is registered";
            return null;
        }
        if (_http.DefaultRequestHeaders.Authorization is null)
        {
            problem = "REST issues are disabled and the GitHub GraphQL API requires authentication";
            return null;
        }

        var body = GetGraph(LegacyIssueQuery, nodeId, ref _issueReadOutage, out problem);
        if (body is null) return null;

        using var doc = JsonDocument.Parse(body);
        if (Property(doc.RootElement, "errors").ValueKind != JsonValueKind.Undefined)
        {
            problem = "GitHub GraphQL reported an error retrieving the legacy issue";
            return null;
        }

        var node = Property(Property(doc.RootElement, "data"), "node");
        var number = Property(node, "number");
        var repository = Property(node, "repository");
        if (StringProperty(node, "__typename") != "Issue"
            || StringProperty(node, "id") != nodeId
            || number.ValueKind != JsonValueKind.Number || !number.TryGetInt32(out var actualIssue) || actualIssue != issue
            || StringProperty(repository, "visibility") != "PUBLIC"
            || !string.Equals(StringProperty(repository, "nameWithOwner"), _repository,
                StringComparison.OrdinalIgnoreCase))
        {
            problem = "the GitHub GraphQL answer did not identify the requested legacy issue";
            return null;
        }

        switch (StringProperty(node, "state"))
        {
            case "OPEN": return true;
            case "CLOSED": return false;
            default:
                problem = "the GitHub GraphQL answer has no recognized issue state";
                return null;
        }
    }

    private static JsonElement Property(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) ? value : default;

    private static string? StringProperty(JsonElement parent, string name)
    {
        var value = Property(parent, name);
        if (value.ValueKind != JsonValueKind.String) return null;
        try { return value.GetString(); }
        catch (InvalidOperationException)
        {
            // JsonDocument can accept an isolated surrogate escape that GetString cannot decode.
            return null;
        }
    }

    private string? GetGraph(string query, string id, ref string? outage, out string? problem, HttpClient? client = null) =>
        Send(() => new HttpRequestMessage(HttpMethod.Post, "https://api.github.com/graphql")
        {
            Content = JsonContent.Create(new { query, variables = new { id } }),
        }, ref outage, out _, out problem, client);

    /// <summary>The body of a successful answer, or null with <paramref name="problem"/>.</summary>
    private string? Send(Func<HttpRequestMessage> request, ref string? outage, out HttpStatusCode? status, out string? problem,
        HttpClient? client = null)
    {
        status = null;
        problem = Volatile.Read(ref outage);
        if (problem is not null) return null;
        for (var attempt = 1; ; attempt++)
        {
            TimeSpan? retryAfter = null;
            var usedUp = false;
            try
            {
                using var message = request();
                using var response = (client ?? _http).SendAsync(message).GetAwaiter().GetResult();
                status = response.StatusCode;
                if (response.IsSuccessStatusCode)
                {
                    // An error page served as success is a transient fault too.
                    var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    using var parsed = JsonDocument.Parse(body, new JsonDocumentOptions { AllowDuplicateProperties = false });
                    problem = null;
                    return body;
                }
                var code = (int)response.StatusCode;
                problem = ProjectPilotActive ? $"HTTP {code}" : $"HTTP {code} {response.ReasonPhrase}";
                // 401, 404 and the like are about this request: asking again changes nothing.
                if (code is < 500 and not 403 and not 429) return null;
                retryAfter = response.Headers.RetryAfter?.Delta;
                usedUp = response.Headers.TryGetValues("x-ratelimit-remaining", out var left) && left.FirstOrDefault() == "0";
                if (usedUp) problem += ", the hour's rate limit is used up";
            }
            catch (JsonException) { problem = "GitHub returned invalid JSON"; }
            catch (Exception e)
            {
                problem = ProjectPilotActive ? "GitHub request failed" : $"{e.GetType().Name}: {e.Message}";
            }

            if (usedUp || attempt >= _attempts)
            {
                Volatile.Write(ref outage, problem);
                return null;
            }
            _wait(retryAfter is { } after && after <= LongestWait ? after : TimeSpan.FromSeconds(3 * attempt));
        }
    }
}
