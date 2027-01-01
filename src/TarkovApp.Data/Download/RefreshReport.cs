namespace TarkovApp.Data;

public enum EndpointStatus
{
    /// <summary>A new copy passed the checks and replaced the old one.</summary>
    Updated,

    /// <summary>The server said the local copy is current (HTTP 304).</summary>
    NotModified,

    /// <summary>A new payload was received but failed the checks; the old copy stays.</summary>
    Rejected,

    /// <summary>The server could not be reached or answered with an error; the old copy stays.</summary>
    Unavailable,
}

public sealed record EndpointResult(string Name, EndpointStatus Status, string? Message = null);

/// <summary>What one refresh did, endpoint by endpoint.</summary>
public sealed record RefreshReport(GameMode Mode, DateTimeOffset CheckedAt, IReadOnlyList<EndpointResult> Endpoints)
{
    public bool Changed => Endpoints.Any(endpoint => endpoint.Status == EndpointStatus.Updated);

    /// <summary>True when every endpoint was either updated or confirmed current.</summary>
    public bool Complete => Endpoints.All(endpoint => endpoint.Status is EndpointStatus.Updated or EndpointStatus.NotModified);

    /// <summary>One line per endpoint that kept its old copy, for the app's warnings.</summary>
    public IReadOnlyList<string> Warnings => Endpoints
        .Where(endpoint => endpoint.Status is EndpointStatus.Rejected or EndpointStatus.Unavailable)
        .Select(endpoint => $"{endpoint.Name}: {endpoint.Message ?? endpoint.Status.ToString()}")
        .ToList();
}
