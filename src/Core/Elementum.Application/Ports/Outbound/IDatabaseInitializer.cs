namespace Elementum.Application.Ports.Outbound;

/// <summary>
/// Secondary / Driven Outbound Port: Prepares the database before it is used.
/// </summary>
public interface IDatabaseInitializer
{
    /// <summary>
    /// Updates the tables and adds missing metals. After the first success, it does nothing, so it can be called before
    /// every use. The API and several Workers may call it at the same time.
    /// </summary>
    Task InitializeAsync(CancellationToken cancellationToken = default);
}
