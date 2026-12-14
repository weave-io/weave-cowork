namespace CoWork.Runner.Tests.Support;

/// <summary>A fact about Preview's headless browser, which needs Chrome or Chromium where the tests run (on PATH, or named by COWORK_CHROMIUM);
/// skipped where there's none. CI's Ubuntu has Google Chrome.</summary>
public sealed class ChromiumFactAttribute : FactAttribute
{
    public ChromiumFactAttribute() { if (PreviewBrowser.Find() is null) Skip = "No Chrome or Chromium here (set COWORK_CHROMIUM to one)."; }
}
