using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CoWork.Server;

/// <summary>
/// The issuer presets a service is made from (Identity): data in <c>service-presets.json</c>, not code. A preset says which claim in a job's token
/// holds each thing a service can match (repository, ref, workflow, environment, sub) and, where the claim holds more, a pattern whose one group
/// is the part matched and shown. The server knows no issuer by name.
/// </summary>
public sealed class ServicePresets
{
    /// <summary>What a service can match, besides the audience, in this order.</summary>
    public static readonly string[] Fields = ["repository", "ref", "workflow", "environment", "sub"];

    public sealed record Field(string Claim, string? Pattern, string? Example);
    public sealed record Preset(string Id, string Name, string Issuer, string? IssuerPlaceholder, bool IssuerFixed, IReadOnlyDictionary<string, Field> Fields,
        string? Run, string? Job)
    {
        /// <summary>The value a token gives for one of the service's fields: its claim, through the pattern when there is one; null when it has none.</summary>
        public string? Value(IReadOnlyDictionary<string, string> claims, string field)
        {
            if (!Fields.TryGetValue(field, out var f) || !claims.TryGetValue(f.Claim, out var v)) return null;
            if (f.Pattern is null) return v;
            var m = Regex.Match(v, f.Pattern, RegexOptions.None, TimeSpan.FromMilliseconds(100));
            return m.Success && m.Groups.Count > 1 ? m.Groups[1].Value : null;
        }
    }

    sealed record FileShape([property: JsonPropertyName("presets")] List<PresetShape> Presets);
    sealed record PresetShape(string Id, string Name, string? Issuer, string? IssuerPlaceholder, bool IssuerFixed, Dictionary<string, Field> Fields, string? Run, string? Job);

    public IReadOnlyList<Preset> All { get; }

    public ServicePresets() : this(Embedded()) { }

    public ServicePresets(string json)
    {
        var file = JsonSerializer.Deserialize<FileShape>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        All = file.Presets.Select(p => new Preset(p.Id, p.Name, p.Issuer ?? "", p.IssuerPlaceholder, p.IssuerFixed,
            p.Fields.Where(f => Fields.Contains(f.Key)).ToDictionary(f => f.Key, f => f.Value), p.Run, p.Job)).ToList();
    }

    public Preset? Find(string? id) => All.FirstOrDefault(p => p.Id == id);

    static string Embedded()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("CoWork.Server.service-presets.json")
            ?? throw new InvalidOperationException("service-presets.json isn't embedded.");
        return new StreamReader(s).ReadToEnd();
    }
}
