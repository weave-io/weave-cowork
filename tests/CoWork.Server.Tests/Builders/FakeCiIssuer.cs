using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CoWork.Server.Tests;

/// <summary>A CI system's OIDC issuer inside the test process: its discovery document and its keys (the server reads them over HTTP, through
/// <see cref="ServiceTokens.HttpClientName"/>), and <see cref="TokenFor"/>, what a job's runner gives the job: a short-lived token signed RS256.
/// It answers for whatever issuer address it's given, so a test can stand in for a preset's fixed issuer too.</summary>
public sealed class FakeCiIssuer(string issuer = FakeCiIssuer.Address) : HttpMessageHandler
{
    public const string Address = "https://ci.lumen.test";

    // one key for the whole run, as in FakeIssuer: making an RSA key is slow
    static readonly RsaSecurityKey FirstKey = new(RSA.Create(2048)) { KeyId = "ci-key-1" };
    static readonly RsaSecurityKey RotatedKey = new(RSA.Create(2048)) { KeyId = "ci-key-2" };
    /// <summary>A key nobody publishes: a token signed with it is a forgery.</summary>
    public static readonly RsaSecurityKey ForgedKey = new(RSA.Create(2048)) { KeyId = "ci-key-1" };

    RsaSecurityKey _key = FirstKey;
    public int KeyReads;
    public string Issuer => issuer;

    /// <summary>The issuer starts signing with a new key and publishes only that one.</summary>
    public void RotateKeys() => _key = RotatedKey;

    /// <summary>A token for a job, with these claims, for <paramref name="audience"/>; it expires in <paramref name="lifetime"/> (5 minutes).</summary>
    public string TokenFor(IReadOnlyDictionary<string, object> claims, string audience, TimeSpan? lifetime = null, SecurityKey? signedWith = null)
    {
        var now = DateTime.UtcNow;
        var expires = now + (lifetime ?? TimeSpan.FromMinutes(5));
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer, Audience = audience, Claims = claims.ToDictionary(kv => kv.Key, kv => kv.Value),
            IssuedAt = expires < now ? expires.AddMinutes(-5) : now, NotBefore = expires < now ? expires.AddMinutes(-5) : now.AddSeconds(-5), Expires = expires,
            SigningCredentials = new SigningCredentials(signedWith ?? _key, SecurityAlgorithms.RsaSha256),
        });
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        if (!req.RequestUri!.ToString().StartsWith(issuer, StringComparison.Ordinal)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        switch (req.RequestUri.AbsolutePath)
        {
            case "/.well-known/openid-configuration":
                return Task.FromResult(Json(new { issuer, jwks_uri = $"{issuer}/keys", id_token_signing_alg_values_supported = new[] { "RS256" } }));
            case "/keys":
                Interlocked.Increment(ref KeyReads);
                var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(_key);
                return Task.FromResult(Json(new { keys = new[] { new { kty = "RSA", use = "sig", alg = "RS256", kid = jwk.Kid, n = jwk.N, e = jwk.E } } }));
        }
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    static HttpResponseMessage Json(object o) => new(HttpStatusCode.OK) { Content = JsonContent.Create(o) };
}
