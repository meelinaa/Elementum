namespace Elementum.Worker.Inbound.Jobs;

/// <summary>
/// The ingestion was stopped because it lost its distributed lock. Another instance may already be running.
/// </summary>
public sealed class IngestionLockLostException(string resource, Exception innerException)
    : Exception($"The distributed lock '{resource}' was lost during the ingestion.", innerException);
