using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace SupportTickets.Tests;

public class RepositoryHygieneTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly string[] SecretKeyWords = ["ApiKey", "Password", "Secret", "Token"];

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SupportTickets.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static IEnumerable<(string Path, string Value)> NonEmptyStrings(JsonElement element, string path)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in element.EnumerateObject())
                    foreach (var item in NonEmptyStrings(p.Value, path + ":" + p.Name))
                        yield return item;
                break;
            case JsonValueKind.Array:
                var i = 0;
                foreach (var e in element.EnumerateArray())
                    foreach (var item in NonEmptyStrings(e, $"{path}:{i++}"))
                        yield return item;
                break;
            case JsonValueKind.String when !string.IsNullOrEmpty(element.GetString()):
                yield return (path, element.GetString()!);
                break;
        }
    }

    private static List<string> FinalStageInstructions()
    {
        var lines = File.ReadAllLines(Path.Combine(RepoRoot(), "src", "SupportTickets", "Dockerfile"))
            .Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
        var lastFrom = lines.FindLastIndex(l => l.StartsWith("FROM ", StringComparison.OrdinalIgnoreCase));
        return lines.Skip(lastFrom).ToList();
    }

    [Fact]
    public void Base_images_are_pinned_to_exact_versions_and_the_runtime_is_patched()
    {
        var images = File.ReadAllLines(Path.Combine(RepoRoot(), "src", "SupportTickets", "Dockerfile"))
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("FROM ", StringComparison.OrdinalIgnoreCase))
            .Select(l => l[5..].Split(' ', StringSplitOptions.RemoveEmptyEntries)[0])
            .ToList();
        Assert.NotEmpty(images);

        foreach (var image in images)
        {
            var tag = image.Contains(':') ? image[(image.LastIndexOf(':') + 1)..] : "";
            Assert.True(System.Text.RegularExpressions.Regex.IsMatch(tag, @"^\d+\.\d+\.\d+$"),
                $"Base image '{image}' is not pinned to an exact major.minor.patch version tag.");
        }

        var aspnet = images.Single(i => i.StartsWith("mcr.microsoft.com/dotnet/aspnet:", StringComparison.Ordinal));
        Assert.True(Version.Parse(aspnet[(aspnet.IndexOf(':') + 1)..]) >= new Version(10, 0, 15),
            $"Runtime image '{aspnet}' is older than 10.0.15, which fixes the known vulnerabilities.");
    }

    [Fact]
    public void The_container_runs_as_a_non_root_user()
    {
        var stage = FinalStageInstructions();

        var userIndex = stage.FindLastIndex(l => l.StartsWith("USER ", StringComparison.OrdinalIgnoreCase));
        Assert.True(userIndex >= 0, "The final stage sets no USER.");
        var user = stage[userIndex][5..].Trim();
        Assert.DoesNotContain(user, new[] { "root", "0", "0:0", "root:root" });
        Assert.DoesNotContain(stage.Skip(userIndex + 1), l => l.StartsWith("RUN ", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_container_exposes_only_port_8080()
    {
        var stage = FinalStageInstructions();

        Assert.Equal(["EXPOSE 8080"], stage.Where(l => l.StartsWith("EXPOSE ", StringComparison.OrdinalIgnoreCase)));
        Assert.Contains(stage, l => l.StartsWith("ENV ASPNETCORE_HTTP_PORTS=8080", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_database_lives_in_a_directory_the_non_root_user_owns()
    {
        var stage = FinalStageInstructions();

        Assert.Contains(stage, l => l.Contains("ConnectionStrings__TicketDb", StringComparison.Ordinal) && l.Contains("/data/tickets.db"));
        Assert.Contains(stage, l => l.StartsWith("RUN ", StringComparison.OrdinalIgnoreCase) && l.Contains("mkdir") && l.Contains("/data") && l.Contains("chown"));
    }

    [Theory]
    [InlineData("src/SupportTickets/SupportTickets.csproj", "Microsoft.EntityFrameworkCore.Sqlite")]
    [InlineData("tests/SupportTickets.Tests/SupportTickets.Tests.csproj",
        "Microsoft.AspNetCore.Mvc.Testing", "Microsoft.NET.Test.Sdk", "xunit", "xunit.runner.visualstudio")]
    public void No_packages_were_added_for_the_security_changes(string project, params string[] expected)
    {
        var packages = System.Xml.Linq.XDocument.Load(Path.Combine(RepoRoot(), project))
            .Descendants("PackageReference").Select(p => (string)p.Attribute("Include")!).Order().ToList();

        Assert.Equal(expected.Order(), packages);
    }

    [Fact]
    public void Appsettings_files_contain_no_secret_values()
    {
        var files = Directory.GetFiles(Path.Combine(RepoRoot(), "src", "SupportTickets"), "appsettings*.json");
        Assert.NotEmpty(files);

        var offenders = new List<string>();
        foreach (var file in files)
        {
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            offenders.AddRange(NonEmptyStrings(json.RootElement, "")
                .Where(s => SecretKeyWords.Any(w => s.Path.Contains(w, StringComparison.OrdinalIgnoreCase)))
                .Select(s => $"{Path.GetFileName(file)}{s.Path}"));
        }

        Assert.True(offenders.Count == 0, "Secret values in configuration files: " + string.Join(", ", offenders));
    }

    private async Task<(HttpStatusCode Status, string Logs)> CreateTicketWithKeyAsync(string? key)
    {
        var logs = new CapturingLoggerProvider();
        using var app = factory.WithWebHostBuilder(b =>
        {
            // An empty value overrides any key a developer has in user-secrets.
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Notifications:ApiKey"] = key ?? "" }));
            b.ConfigureLogging(l => l.AddProvider(logs));
        });
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "alice");

        var response = await client.PostAsJsonAsync("/tickets", new { title = "t", description = "d" });

        return (response.StatusCode, string.Join("\n", logs.Entries));
    }

    [Fact]
    public async Task The_notifier_uses_a_key_supplied_through_configuration()
    {
        var (status, logs) = await CreateTicketWithKeyAsync("configured-key-123");

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Contains("API key configured: True", logs);
    }

    [Fact]
    public async Task Tickets_can_be_created_when_no_key_is_configured()
    {
        var (status, logs) = await CreateTicketWithKeyAsync(null);

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Contains("API key configured: False", logs);
    }
}
