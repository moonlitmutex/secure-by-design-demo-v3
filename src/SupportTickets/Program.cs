using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<TicketDb>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("TicketDb") ?? "Data Source=tickets.db"));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddSingleton<ISupportNotifier, SupportNotifier>();
builder.Services.AddProblemDetails();

builder.Services.AddAuthentication(DemoUserIdAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, DemoUserIdAuthenticationHandler>(DemoUserIdAuthenticationHandler.SchemeName, null);
// Deny by default: every endpoint needs an authenticated caller unless it is explicitly anonymous.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

var app = builder.Build();

// Same generic problem-details errors in every environment: no developer exception page, no stack traces.
app.UseExceptionHandler();
app.UseStatusCodePages();

app.UseAuthentication();
app.UseAuthorization();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<TicketDb>();
    db.Database.EnsureCreated();

    if (!db.Tickets.Any())
    {
        var now = DateTime.UtcNow;
        db.Tickets.AddRange(
            new Ticket { Title = "Cannot log in", Description = "Login page returns an error.", Status = TicketStatus.Open, OwnerId = "alice", CreatedAt = now.AddDays(-3) },
            new Ticket { Title = "Invoice is wrong", Description = "The March invoice shows the wrong total.", Status = TicketStatus.InProgress, OwnerId = "alice", CreatedAt = now.AddDays(-2) },
            new Ticket { Title = "Feature question", Description = "How do I export my data?", Status = TicketStatus.Closed, OwnerId = "alice", CreatedAt = now.AddDays(-1) },
            new Ticket { Title = "Password reset email missing", Description = "I never received the reset email.", Status = TicketStatus.Open, OwnerId = "bob", CreatedAt = now.AddDays(-2) },
            new Ticket { Title = "Slow dashboard", Description = "The dashboard takes a long time to load.", Status = TicketStatus.InProgress, OwnerId = "bob", CreatedAt = now.AddDays(-1) });
        db.SaveChanges();
    }
}

app.MapPost("/tickets", async (HttpRequest http, ClaimsPrincipal user, TicketDb db, ISupportNotifier notifier, CancellationToken ct) =>
{
    if (!http.HasJsonContentType())
        return Results.Problem(statusCode: StatusCodes.Status415UnsupportedMediaType, title: "Unsupported media type.");

    // Read at most the limit ourselves so the size rule holds in every host, not just Kestrel.
    var body = await TicketInput.ReadBoundedAsync(http.Body, ct);
    if (body is null)
        return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "Request body too large.");

    if (!TicketInput.TryParse(body, out var title, out var description))
        return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Invalid request.");

    // The server owns id, owner, status and timestamp; the client only supplies title and description.
    var ticket = new Ticket
    {
        Title = title,
        Description = description,
        Status = TicketStatus.Open,
        OwnerId = user.FindFirstValue(ClaimTypes.NameIdentifier)!,
        CreatedAt = DateTime.UtcNow,
    };

    db.Tickets.Add(ticket);
    await db.SaveChangesAsync();
    notifier.TicketCreated(ticket);

    return Results.Created($"/tickets/{ticket.Id}", TicketResponse.From(ticket));
});

// Ownership is part of the query, so a ticket owned by someone else looks exactly like a missing one.
app.MapGet("/tickets/{id:int}", async (int id, ClaimsPrincipal user, TicketDb db) =>
{
    var owner = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
    var ticket = await db.Tickets.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id && t.OwnerId == owner);
    return ticket is null ? Results.NotFound() : Results.Ok(TicketResponse.From(ticket));
});

app.MapGet("/tickets", async (ClaimsPrincipal user, TicketDb db) =>
{
    var owner = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
    var tickets = await db.Tickets.AsNoTracking()
        .Where(t => t.OwnerId == owner)
        .OrderByDescending(t => t.CreatedAt)
        .ToListAsync();
    return tickets.Select(TicketResponse.From);
});

app.Run();

public enum TicketStatus { Open, InProgress, Closed }

// What a client may send when creating a ticket. Any other field in the body is ignored.
public record CreateTicketRequest(string? Title, string? Description);

public static class TicketInput
{
    public const int MaxBodyBytes = 16 * 1024;
    public const int MaxTitleLength = 200;
    public const int MaxDescriptionLength = 4000;

    // Returns null when the body is larger than MaxBodyBytes.
    public static async Task<byte[]?> ReadBoundedAsync(Stream stream, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBodyBytes)
                return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    public static bool TryParse(byte[] body, out string title, out string description)
    {
        title = description = "";
        CreateTicketRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<CreateTicketRequest>(body, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return false;
        }

        var t = request?.Title?.Trim();
        var d = request?.Description?.Trim();
        if (string.IsNullOrEmpty(t) || t.Length > MaxTitleLength) return false;
        if (string.IsNullOrEmpty(d) || d.Length > MaxDescriptionLength) return false;

        (title, description) = (t, d);
        return true;
    }
}

public record TicketResponse(int Id, string Title, string Description, TicketStatus Status, string OwnerId, DateTime CreatedAt)
{
    public static TicketResponse From(Ticket t) => new(t.Id, t.Title, t.Description, t.Status, t.OwnerId, t.CreatedAt);
}

public class Ticket
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public TicketStatus Status { get; set; }
    public string OwnerId { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public class TicketDb(DbContextOptions<TicketDb> options) : DbContext(options)
{
    public DbSet<Ticket> Tickets => Set<Ticket>();
}

public interface ISupportNotifier
{
    void TicketCreated(Ticket ticket);
}

// Tells the support team about new tickets.
public class SupportNotifier(IConfiguration config, ILogger<SupportNotifier> logger) : ISupportNotifier
{
    private readonly string apiKey = config["Notifications:ApiKey"] ?? "";

    // Demo stub: a real implementation would call the notification service with the API key.
    public void TicketCreated(Ticket ticket) =>
        logger.LogInformation("Notification queued for ticket {TicketId} (API key configured: {Configured})", ticket.Id, apiKey.Length > 0);
}

public partial class Program { }
