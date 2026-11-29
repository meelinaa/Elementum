using System.Globalization;

namespace Elementum.UnitTests;

/// <summary>Uses another culture until it is disposed.</summary>
internal sealed class CultureScope : IDisposable
{
    private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

    public CultureScope(string culture) => CultureInfo.CurrentCulture = new CultureInfo(culture);

    public void Dispose() => CultureInfo.CurrentCulture = _previous;
}
