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
        CliOutputHelper.RenderBoxText("Elementum is a production-ready precious metals tracking &");
        CliOutputHelper.RenderBoxText("technical analysis platform designed with Clean Architecture");
        CliOutputHelper.RenderBoxText("and Hexagonal Ports/Adapters patterns in .NET 11.");
        CliOutputHelper.RenderBoxText("");
        CliOutputHelper.RenderBoxText("Supported assets: Gold (XAU), Silver (XAG), Platinum (XPT),");
        CliOutputHelper.RenderBoxText("and Palladium (XPD) with live spot quotes and indicators.");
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
