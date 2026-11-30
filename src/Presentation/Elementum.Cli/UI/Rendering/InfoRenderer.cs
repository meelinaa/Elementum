using Elementum.Cli.Config;
using Elementum.Cli.Constants;
using Elementum.Cli.Logging;
using Elementum.Cli.UI.Output;

namespace Elementum.Cli.UI.Rendering;

/// <summary>
/// Dedicated renderer for the CLI Info view: what Elementum is, and which API and log files this CLI uses.
/// </summary>
public static class InfoRenderer
{
    public static void Render(CliSettings settings)
    {
        CliOutputHelper.RenderViewHeader(CliStrings.InfoTitle);

        CliOutputHelper.RenderSectionTitle("About Elementum");
        CliOutputHelper.RenderBoxText("Elementum saves the prices of precious metals, calculates daily");
        CliOutputHelper.RenderBoxText("candles and trading indicators, and shows them in charts. It is");
        CliOutputHelper.RenderBoxText("a portfolio project with .NET 11 and a hexagonal architecture.");
        CliOutputHelper.RenderBoxText("");
        CliOutputHelper.RenderBoxText("Metals: gold (XAU), silver (XAG), platinum (XPT), and palladium");
        CliOutputHelper.RenderBoxText("(XPD). Their prices are usually a few minutes old.");
        CliOutputHelper.RenderBoxBottom();

        CliOutputHelper.RenderSectionTitle("This application");
        CliOutputHelper.RenderBoxText("API address:");
        CliOutputHelper.RenderBoxText(settings.ApiBaseUrl.ToString());
        CliOutputHelper.RenderBoxText("");
        CliOutputHelper.RenderBoxText($"Log files of the last {CliLogFile.RetentionDays} days:");
        CliOutputHelper.RenderBoxText(settings.LogFolder);
        CliOutputHelper.RenderBoxBottom();

        CliOutputHelper.RenderViewFooter();
    }
}
