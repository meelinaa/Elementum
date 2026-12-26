# Screenshots

The [root README](../../README.md#screenshots) and the [README of the CLI](../../src/Presentation/Elementum.Cli/README.md) use these images. They only show sample data.

| File | Content |
|------|---------|
| `cli-demo.gif` | Demo of the CLI. The yellow badge shows the pressed key. |
| `cli-main-menu.png`, `cli-dashboard.png`, `cli-trading.png`, `cli-history.png`, `cli-info.png` | The views of the CLI |
| `api-reference.png` | API reference (`/scalar/v1`) of a running API. The address in the example is the default one. |
| `grafana-dashboard.png` | Grafana dashboard of a full test setup with a fake metals API. It had one short outage, and more requests than the rate limit allows. |

The images of the CLI show the output of the real application in a drawn terminal window. Only the API is replaced by fixed sample data.

**After changes to the interface**, please update the affected images:

- Use PNG files with twice the displayed size, so the text is sharp on every display.
- Reduce the number of colors to 256. This makes the files about 60 % smaller, without a visible difference.
- Do not show any private data, for example user names in paths.
- Also update the alternative texts (`alt`) in both READMEs. They describe the images for people who cannot see them.
