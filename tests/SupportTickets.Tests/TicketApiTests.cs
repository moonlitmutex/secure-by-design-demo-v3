using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace SupportTickets.Tests;

public class TicketApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private HttpClient ClientFor(string user)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", user);
        return client;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string[]? userIds, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (userIds is not null)
            request.Headers.TryAddWithoutValidation("X-User-Id", userIds);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await factory.CreateClient().SendAsync(request);
    }

    private async Task<List<JsonElement>> ListAsync(string user) =>
        (await ClientFor(user).GetFromJsonAsync<JsonElement>("/tickets")).EnumerateArray().ToList();

    public static IEnumerable<object?[]> InvalidIdentities() =>
    [
        [null],
        [""],
        ["   "],
        [new string('a', 65)],
        ["ali ce"],
        ["alice;drop"],
        ["../alice"],
        ["élise"],
        ["alice,bob"],
    ];

    [Theory]
    [MemberData(nameof(InvalidIdentities))]
    public async Task Requests_without_a_valid_identity_get_401_and_create_nothing(string? userId)
    {
        string[]? header = userId is null ? null : [userId];
        var title = "must-not-exist-" + Guid.NewGuid();

        var list = await SendAsync(HttpMethod.Get, "/tickets", header);
        var view = await SendAsync(HttpMethod.Get, "/tickets/1", header);
        var create = await SendAsync(HttpMethod.Post, "/tickets", header, new { title, description = "d" });

        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, view.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, create.StatusCode);
        Assert.DoesNotContain("alice", await list.Content.ReadAsStringAsync());
        Assert.DoesNotContain(await ListAsync("alice"), t => t.GetProperty("title").GetString() == title);
    }

    [Fact]
    public async Task A_repeated_identity_header_gets_401()
    {
        var response = await SendAsync(HttpMethod.Get, "/tickets", ["alice", "bob"]);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("alice")]
    [InlineData("user.name_1-x")]
    [InlineData("a")]
    public async Task A_valid_identity_is_accepted(string userId)
    {
        var response = await SendAsync(HttpMethod.Get, "/tickets", [userId]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task An_authorization_fallback_policy_requires_an_authenticated_user()
    {
        var provider = factory.Services.GetRequiredService<IAuthorizationPolicyProvider>();

        var policy = await provider.GetFallbackPolicyAsync();

        Assert.NotNull(policy);
        Assert.Contains(policy.Requirements, r => r is DenyAnonymousAuthorizationRequirement);
    }

    [Fact]
    public async Task Another_users_ticket_is_indistinguishable_from_a_missing_one()
    {
        var notOwned = await ClientFor("bob").GetAsync("/tickets/1");
        var missing = await ClientFor("bob").GetAsync("/tickets/999999");

        Assert.Equal(HttpStatusCode.NotFound, notOwned.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        var notOwnedBody = await notOwned.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Cannot log in", notOwnedBody);
        Assert.DoesNotContain("alice", notOwnedBody);
        Assert.Equal(await NormalizedBodyAsync(missing), NormalizedBodyAsync(notOwnedBody));
    }

    private static async Task<string> NormalizedBodyAsync(HttpResponseMessage response) =>
        NormalizedBodyAsync(await response.Content.ReadAsStringAsync());

    // Problem details carry a per-request trace id; everything else must be identical.
    private static string NormalizedBodyAsync(string body) =>
        string.IsNullOrWhiteSpace(body)
            ? ""
            : string.Join(",", JsonDocument.Parse(body).RootElement.EnumerateObject()
                .Where(p => p.Name != "traceId").OrderBy(p => p.Name).Select(p => $"{p.Name}={p.Value}"));

    [Fact]
    public async Task Lists_contain_only_the_callers_own_tickets()
    {
        var alice = await ListAsync("alice");
        var bob = await ListAsync("bob");

        Assert.NotEmpty(alice);
        Assert.NotEmpty(bob);
        Assert.All(alice, t => Assert.Equal("alice", t.GetProperty("ownerId").GetString()));
        Assert.All(bob, t => Assert.Equal("bob", t.GetProperty("ownerId").GetString()));
        Assert.Empty(alice.Select(t => t.GetProperty("id").GetInt32()).Intersect(bob.Select(t => t.GetProperty("id").GetInt32())));
    }

    [Fact]
    public async Task Server_owned_fields_in_the_create_body_are_not_applied()
    {
        var title = "mass-assignment-" + Guid.NewGuid();

        var response = await ClientFor("alice").PostAsJsonAsync("/tickets", new
        {
            title,
            description = "d",
            id = 1,
            ownerId = "bob",
            status = "Closed",
            createdAt = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEqual(1, created.GetProperty("id").GetInt32());
        Assert.Equal("alice", created.GetProperty("ownerId").GetString());
        Assert.Equal("Open", created.GetProperty("status").GetString());
        Assert.True(DateTime.UtcNow - created.GetProperty("createdAt").GetDateTime().ToUniversalTime() < TimeSpan.FromMinutes(1));
        Assert.DoesNotContain(await ListAsync("bob"), t => t.GetProperty("title").GetString() == title);
        Assert.Contains(await ListAsync("alice"), t => t.GetProperty("title").GetString() == title);
    }

    private async Task<HttpResponseMessage> PostRawAsync(string user, string body, string contentType = "application/json")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/tickets")
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, contentType),
        };
        request.Headers.Add("X-User-Id", user);
        return await factory.CreateClient().SendAsync(request);
    }

    private static string Json(string? title, string? description) =>
        JsonSerializer.Serialize(new { title, description });

    [Fact]
    public async Task Title_and_description_at_their_maximum_length_are_accepted()
    {
        var response = await PostRawAsync("alice", Json(new string('t', 200), new string('d', 4000)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    public static IEnumerable<object?[]> InvalidTicketBodies() =>
    [
        ["{\"description\":\"d\"}"],
        ["{\"title\":\"t\"}"],
        [JsonSerializer.Serialize(new { title = "", description = "d" })],
        [JsonSerializer.Serialize(new { title = "   ", description = "d" })],
        [JsonSerializer.Serialize(new { title = "t", description = "" })],
        [JsonSerializer.Serialize(new { title = "t", description = " \t " })],
        [JsonSerializer.Serialize(new { title = new string('t', 201), description = "d" })],
        [JsonSerializer.Serialize(new { title = "t", description = new string('d', 4001) })],
        [JsonSerializer.Serialize(new { title = new string('t', 10_000), description = "d" })],
        ["{\"title\":null,\"description\":null}"],
        ["{not json"],
        [""],
        ["[]"],
        ["null"],
        ["\"just a string\""],
        ["{\"title\":123,\"description\":\"d\"}"],
        ["{\"title\":{\"a\":1},\"description\":\"d\"}"],
        ["{\"title\":\"t\",\"description\":[\"d\"]}"],
    ];

    [Theory]
    [MemberData(nameof(InvalidTicketBodies))]
    public async Task Invalid_or_malformed_create_bodies_get_400_and_create_nothing(string body)
    {
        var before = (await ListAsync("alice")).Count;

        var response = await PostRawAsync("alice", body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before, (await ListAsync("alice")).Count);
    }

    [Fact]
    public async Task A_non_json_content_type_gets_415_and_creates_nothing()
    {
        var before = (await ListAsync("alice")).Count;

        var response = await PostRawAsync("alice", Json("t", "d"), "text/plain");

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(before, (await ListAsync("alice")).Count);
    }

    [Fact]
    public async Task A_body_over_16_KB_gets_413_and_creates_nothing()
    {
        var before = (await ListAsync("alice")).Count;
        var body = JsonSerializer.Serialize(new { title = "t", description = "d", padding = new string('x', 17 * 1024) });

        var response = await PostRawAsync("alice", body);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(before, (await ListAsync("alice")).Count);
    }

    [Fact]
    public async Task A_non_numeric_ticket_id_is_not_found()
    {
        var response = await ClientFor("alice").GetAsync("/tickets/abc");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Create_returns_the_new_ticket_as_open_and_owned_by_the_caller()
    {
        var response = await ClientFor("alice").PostAsJsonAsync("/tickets",
            new { title = "Printer is not working", description = "The office printer shows an error." });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("id").GetInt32() > 0);
        Assert.Equal("Open", json.RootElement.GetProperty("status").GetString());
        Assert.Equal("alice", json.RootElement.GetProperty("ownerId").GetString());
    }

    [Fact]
    public async Task Owner_can_view_a_ticket_by_id()
    {
        var response = await ClientFor("alice").GetAsync("/tickets/1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task List_returns_the_callers_tickets_newest_first()
    {
        var tickets = await ClientFor("bob").GetFromJsonAsync<JsonElement>("/tickets");

        var items = tickets.EnumerateArray().ToList();
        Assert.NotEmpty(items);
        Assert.All(items, t => Assert.Equal("bob", t.GetProperty("ownerId").GetString()));
        var created = items.Select(t => t.GetProperty("createdAt").GetDateTime()).ToList();
        Assert.Equal(created.OrderByDescending(d => d), created);
    }
}
