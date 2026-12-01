using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace SupportTickets.Tests;

public class ErrorAndLoggingTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string ExceptionMessage = "boom-internal-detail-4f2a";

    private sealed class ThrowingNotifier : ISupportNotifier
    {
        public void TicketCreated(Ticket ticket) => throw new InvalidOperationException(ExceptionMessage);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task An_unexpected_failure_returns_a_generic_500_with_no_internals(string environment)
    {
        using var app = factory.WithWebHostBuilder(b =>
        {
            b.UseEnvironment(environment);
            b.ConfigureServices(s => s.AddSingleton<ISupportNotifier>(new ThrowingNotifier()));
        });
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "alice");

        var response = await client.PostAsJsonAsync("/tickets", new { title = "t", description = "d" });

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal(500, JsonDocument.Parse(body).RootElement.GetProperty("status").GetInt32());
        AssertNoLeaks(body);

        // A browser asks for HTML; the developer exception page would answer with a full stack trace.
        using var browserRequest = new HttpRequestMessage(HttpMethod.Post, "/tickets") { Content = JsonContent.Create(new { title = "t", description = "d" }) };
        browserRequest.Headers.Add("Accept", "text/html");
        var browserResponse = await client.SendAsync(browserRequest);

        Assert.Equal(HttpStatusCode.InternalServerError, browserResponse.StatusCode);
        AssertNoLeaks(await browserResponse.Content.ReadAsStringAsync());
    }

    private static void AssertNoLeaks(string body)
    {
        foreach (var leak in new[] { ExceptionMessage, "InvalidOperationException", "ThrowingNotifier", " at ", "Program.cs", "SupportTickets." })
            Assert.DoesNotContain(leak, body);
    }

    [Fact]
    public async Task Rejections_are_problem_details_that_do_not_echo_the_input()
    {
        var marker = "echo-" + Guid.NewGuid().ToString("N");
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "alice");

        var tooLong = await client.PostAsJsonAsync("/tickets", new { title = marker + new string('x', 250), description = "d" });
        var malformed = await client.PostAsync("/tickets", new StringContent("{" + marker, System.Text.Encoding.UTF8, "application/json"));
        var wrongType = await client.PostAsync("/tickets", new StringContent(marker, System.Text.Encoding.UTF8, "text/plain"));
        var badIdentity = await factory.CreateClient().SendAsync(
            new HttpRequestMessage(HttpMethod.Get, "/tickets") { Headers = { { "X-User-Id", "bad id " + marker } } });
        var notFound = await client.GetAsync("/tickets/999999");

        foreach (var response in new[] { tooLong, malformed, wrongType, badIdentity, notFound })
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(marker, body);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal((int)response.StatusCode, JsonDocument.Parse(body).RootElement.GetProperty("status").GetInt32());
        }
    }

    [Fact]
    public async Task Creating_a_ticket_logs_no_secrets_ticket_text_or_identity()
    {
        var logs = new CapturingLoggerProvider();
        const string key = "test-api-key-9c1e7a5b";
        var user = "log-user-" + Guid.NewGuid().ToString("N");
        var title = "log-title-" + Guid.NewGuid().ToString("N");
        var description = "log-description-" + Guid.NewGuid().ToString("N");
        using var app = factory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Notifications:ApiKey"] = key }));
            b.ConfigureLogging(l => l.AddProvider(logs));
        });
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", user);

        var response = await client.PostAsJsonAsync("/tickets", new { title, description });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var all = string.Join("\n", logs.Entries);
        Assert.Contains("Notification queued for ticket", all);
        foreach (var secret in new[] { key, user, title, description })
            Assert.DoesNotContain(secret, all);
    }
}
