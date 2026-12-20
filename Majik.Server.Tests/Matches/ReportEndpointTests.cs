using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Majik.Server.Matches;
using Majik.Server.Tests.Profiles;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using MongoDB.Driver;
using Xunit;

namespace Majik.Server.Tests.Matches;

public class ReportEndpointTests : IClassFixture<TestMongoFixture>
{
    private readonly TestMongoFixture _fixture;
    public ReportEndpointTests(TestMongoFixture fixture) => _fixture = fixture;

    private static async Task<Guid> SeedPlayingMatchOwnedBy(IMongoDatabase db, string ownerSub)
    {
        var id = Guid.NewGuid();
        await new MatchRepository(db).InsertAsync(new Match
        {
            Id = id, State = MatchState.Playing,
            Visibility = MatchVisibility.Public, Format = "constructed", ClockMinutes = 20,
            Creator = new MatchPlayer { Sub = ownerSub, Handle = ownerSub, DeckId = "deck-a", DeckSnapshot = new() },
            Opponent = new MatchPlayer { Sub = "bot:burn", Handle = "Bot", DeckId = "bot", DeckSnapshot = new() },
            GameId = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        }, CancellationToken.None);
        return id;
    }

    private WebApplicationFactory<Program> FactoryWith(IMongoDatabase? db, string? webhookSecret = null)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Mongo:ConnectionString", db is null ? "" : _fixture.ConnectionString);
            if (db is not null) builder.UseSetting("Mongo:Database", db.DatabaseNamespace.DatabaseName);
            // Stale intake configuration cannot turn matched players back on.
            builder.UseSetting("Reporting:Enabled", "true");
            builder.UseSetting("Reporting:TrustedTesterSubs:0", "alice");
            builder.UseSetting("GitHub:RepositoryOwner", "fixture-owner");
            builder.UseSetting("GitHub:RepositoryName", "historical-reports");
            if (webhookSecret is not null) builder.UseSetting("GitHub:WebhookSecret", webhookSecret);

            builder.ConfigureServices(services =>
            {
                services.RemoveAll(typeof(IHostedService));
                services.PostConfigure<AuthenticationOptions>(opts =>
                {
                    opts.DefaultAuthenticateScheme = MatchTestAuthHandler.SchemeName;
                    opts.DefaultChallengeScheme = MatchTestAuthHandler.SchemeName;
                });
                services.AddAuthentication(MatchTestAuthHandler.SchemeName)
                    .AddScheme<AuthenticationSchemeOptions, MatchTestAuthHandler>(
                        MatchTestAuthHandler.SchemeName, _ => { });
            });
        });
    }

    private static HttpClient AuthedClient(WebApplicationFactory<Program> factory, string sub)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(MatchTestAuthHandler.SchemeName, sub);
        return client;
    }

    [Fact]
    public async Task Previously_allowlisted_participant_cannot_submit_a_report()
    {
        var db = _fixture.NewDatabase();
        var matchId = await SeedPlayingMatchOwnedBy(db, "alice");
        using var factory = FactoryWith(db);
        using var client = AuthedClient(factory, "alice");

        var availability = await client.GetFromJsonAsync<CanReportResponse>($"/matches/{matchId}/can-report");
        availability!.CanReport.Should().BeFalse();

        using var resp = await client.PostAsJsonAsync($"/matches/{matchId}/report",
            new { description = "Fixture report", telemetry = new { route = "/fixture-route", buildSha = "fixture-build" } });

        resp.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        var error = await resp.Content.ReadFromJsonAsync<MatchError>();
        error.Should().Be(new MatchError("reporting-unavailable"));
        (await new MatchReportRepository(db).CountBySubSinceAsync("alice", DateTime.UnixEpoch, default)).Should().Be(0);
    }

    [Fact]
    public async Task Retired_routes_keep_authentication_and_work_without_mongo()
    {
        var path = $"/matches/{Guid.NewGuid()}";
        var request = new ReportIssueRequest("Fixture report", Telemetry: null);
        using var factory = FactoryWith(db: null);
        using var anonymous = factory.CreateClient();
        using var loggedIn = AuthedClient(factory, "bob");

        using var anonymousAvailability = await anonymous.GetAsync($"{path}/can-report");
        anonymousAvailability.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var anonymousReport = await anonymous.PostAsJsonAsync($"{path}/report", request);
        anonymousReport.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var availability = await loggedIn.GetFromJsonAsync<CanReportResponse>($"{path}/can-report");
        availability.Should().Be(new CanReportResponse(false));
        using var report = await loggedIn.PostAsJsonAsync($"{path}/report", request);
        report.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await report.Content.ReadFromJsonAsync<MatchError>()).Should().Be(new MatchError("reporting-unavailable"));
    }

    [Fact]
    public async Task A_signed_webhook_still_advances_a_historical_report()
    {
        const string secret = "fixture-webhook-secret";
        var db = _fixture.NewDatabase();
        var reports = new MatchReportRepository(db);
        var id = Guid.NewGuid();
        var createdAt = new DateTime(2026, 6, 20, 10, 0, 0, DateTimeKind.Utc);
        await reports.InsertAsync(new MatchReport
        {
            Id = id, ReporterSub = "alice", MatchId = Guid.NewGuid(), IssueNumber = 50,
            Title = "Fixture historical report", Status = ReportStatus.IssueOpen,
            CreatedAt = createdAt, UpdatedAt = createdAt,
        }, default);
        using var factory = FactoryWith(db, secret);
        using var client = factory.CreateClient();
        const string webhook = """
            {
              "action": "closed",
              "pull_request": { "merged": true, "body": "Closes fixture-owner/historical-reports#50", "merged_at": "2026-06-24T10:00:00Z" },
              "repository": { "full_name": "fixture-owner/fix" }
            }
            """;
        var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(webhook));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/github")
        {
            Content = new StringContent(webhook, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-GitHub-Event", "pull_request");
        request.Headers.Add("X-Hub-Signature-256", "sha256=" + Convert.ToHexString(signature).ToLowerInvariant());

        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var report = await reports.GetByIdAsync(id, default);
        report!.Status.Should().Be(ReportStatus.Merged);
        report.Repo.Should().Be("fixture-owner/fix");
        report.FixMergedAt.Should().Be(new DateTime(2026, 6, 24, 10, 0, 0, DateTimeKind.Utc));
    }
}
