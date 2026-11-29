# Screenshots

The [root README](../../README.md#screenshots) uses these images. They only show sample data.

| File | Content |
|------|---------|
| `cli-main-menu.png`, `cli-dashboard.png`, `cli-trading.png`, `cli-history.png`, `cli-info.png` | Output of the real CLI in a drawn terminal window. Only the API is replaced by fixed sample data. |
| `api-reference.png` | API reference (`/scalar/v1`) of a running API. The address in the example is the default one. |
| `grafana-dashboard.png` | Grafana dashboard of a full test setup with a fake metals API. It had one short outage, and more requests than the rate limit allows. |

**After changes to the interface**, please update the affected images:

- Use PNG files with twice the displayed size, so the text is sharp on every display.
- Reduce the number of colors to 256. This makes the files about 60 % smaller, without a visible difference.
- Do not show any private data, for example user names in paths.
- Also update the alternative text (`alt`) in the README. It describes the image for people who cannot see it.
