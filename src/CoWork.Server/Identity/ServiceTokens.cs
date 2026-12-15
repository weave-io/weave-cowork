using System.Collections.Concurrent;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace CoWork.Server;

/// <summary>
/// Checks a service's OIDC token (Identity): signed with a key its issuer publishes (discovery, then its JWKS; cached, and read again when a
/// token names a key it doesn't know), not expired, from that issuer. The audience and the claims are the service's to match
/// (<see cref="Services"/>). Nothing here knows any issuer: whatever the issuer's discovery document says is where its keys are.
/// </summary>
public sealed class ServiceTokens(IHttpClientFactory http, ILogger<ServiceTokens> log)
{
    /// <summary>The HttpClient the issuers' discovery documents and keys are read with (tests point it at an issuer of their own).</summary>
    public const string HttpClientName = "service-issuers";
    static readonly TimeSpan Skew = TimeSpan.FromSeconds(60);

    readonly ConcurrentDictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> _issuers = new();
    readonly ConcurrentDictionary<string, DateTime> _reread = new();
    /// <summary>A token naming a key the cached set doesn't have reads the issuer's keys again at most this often (so made-up key ids can't
    /// make CoWork hammer an issuer).</summary>
    public static TimeSpan RereadAtMost = TimeSpan.FromMinutes(1);
    readonly JsonWebTokenHandler _handler = new() { MapInboundClaims = false };

    /// <summary>What a token says once it checks out: its claims (as text) and its audiences.</summary>
    public sealed record Checked(IReadOnlyDictionary<string, string> Claims, IReadOnlyList<string> Audiences);

    /// <summary>The issuer a token says it's from, read before anything is checked (to find the services that trust it); null when it isn't a JWT.</summary>
    public static string? IssuerOf(string token)
    {
        try { return new JsonWebToken(token).Issuer is { Length: > 0 } iss ? iss : null; }
        catch (ArgumentException) { return null; }
    }

    /// <summary>An issuer CoWork may read keys from: https, or plain http on this machine (development and the live checks), as for sign-in.</summary>
    public static bool Allowed(string issuer) =>
        Uri.TryCreate(issuer, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback));

    public async Task<(Checked? Ok, string? Error)> Check(string token, string issuer, CancellationToken ct)
    {
        if (!Allowed(issuer)) return (null, $"{issuer} isn't an https address.");
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var keys = _issuers.GetOrAdd(issuer, Manager);
            OpenIdConnectConfiguration config;
            try { config = await keys.GetConfigurationAsync(ct); }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "Couldn't read the keys of {Issuer}", issuer);
                return (null, $"CoWork couldn't read {issuer}'s keys.");
            }
            var result = await _handler.ValidateTokenAsync(token, new TokenValidationParameters
            {
                ValidIssuer = issuer, ValidateIssuer = true,
                ValidateAudience = false,                    // each service names its own audience: Services checks it with the claims
                ValidateLifetime = true, RequireExpirationTime = true, ClockSkew = Skew,
                RequireSignedTokens = true, ValidateIssuerSigningKey = true, IssuerSigningKeys = config.SigningKeys,
            });
            if (result.IsValid)
            {
                var jwt = (JsonWebToken)result.SecurityToken;
                var claims = new Dictionary<string, string>();
                foreach (var c in jwt.Claims) claims.TryAdd(c.Type, c.Value);
                return (new Checked(claims, jwt.Audiences.ToList()), null);
            }
            // a key the cached set doesn't have: the issuer may have rotated its keys; read them again (a new manager reads them before it answers)
            if (attempt == 0 && result.Exception is SecurityTokenSignatureKeyNotFoundException && Reread(issuer)) { _issuers[issuer] = Manager(issuer); continue; }
            return (null, result.Exception switch
            {
                SecurityTokenExpiredException => "The token has expired.",
                SecurityTokenNotYetValidException => "The token isn't valid yet.",
                SecurityTokenNoExpirationException => "The token has no expiry.",
                SecurityTokenInvalidIssuerException => "The token is from another issuer.",
                _ => "The token's signature doesn't check out.",
            });
        }
        return (null, "The token's signature doesn't check out.");
    }

    bool Reread(string issuer)
    {
        var now = DateTime.UtcNow;
        var last = _reread.GetOrAdd(issuer, DateTime.MinValue);
        return now - last >= RereadAtMost && _reread.TryUpdate(issuer, now, last);
    }

    ConfigurationManager<OpenIdConnectConfiguration> Manager(string issuer) =>
        new($"{issuer.TrimEnd('/')}/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever(),
            new HttpDocumentRetriever(http.CreateClient(HttpClientName)) { RequireHttps = !issuer.StartsWith("http://", StringComparison.Ordinal) })
        {
            AutomaticRefreshInterval = TimeSpan.FromHours(12),
        };
}
