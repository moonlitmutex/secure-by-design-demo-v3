using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

// DEMO ONLY: the caller is whoever the X-User-Id header says. It can be spoofed by anyone.
// Replace this handler with a real identity provider; the endpoints only read the authenticated principal.
public sealed partial class DemoUserIdAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "DemoUserId";
    public const string HeaderName = "X-User-Id";

    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}$")]
    private static partial Regex ValidUserId();

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(HeaderName, out var values))
            return Task.FromResult(AuthenticateResult.NoResult());

        // Reject repeated headers, blank values and anything outside the allowed format; never echo the value.
        if (values.Count != 1 || values[0] is not { } userId || !ValidUserId().IsMatch(userId))
            return Task.FromResult(AuthenticateResult.Fail("Invalid caller identity."));

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId)], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
