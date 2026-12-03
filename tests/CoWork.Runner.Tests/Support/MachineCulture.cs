using System.Globalization;

namespace CoWork.Runner.Tests.Support;

/// <summary>Runs a test as on a machine set to another language: sets the current culture and UI culture and puts them back when
/// disposed. German (de-DE) writes a decimal comma ("25,0") and groups thousands with a point.</summary>
public sealed class MachineCulture : IDisposable
{
    readonly CultureInfo _culture = CultureInfo.CurrentCulture, _uiCulture = CultureInfo.CurrentUICulture;

    MachineCulture(string name) { CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name); }

    /// <summary>A machine set to German, with a decimal comma.</summary>
    public static MachineCulture German() => new("de-DE");

    public void Dispose() { CultureInfo.CurrentCulture = _culture; CultureInfo.CurrentUICulture = _uiCulture; }
}
