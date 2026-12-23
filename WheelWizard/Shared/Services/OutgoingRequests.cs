namespace WheelWizard.Shared.Services;

/// <summary>
/// Ends the running web requests when the launcher closes. Their retries wait for an answer first, which would keep the
/// closed program running for up to half a minute on a bad connection, and a new start would only be handed over to it.
/// </summary>
public sealed class OutgoingRequests : IDisposable
{
    private readonly CancellationTokenSource _closing = new();

    public OutgoingRequests() => Closing = _closing.Token;

    public CancellationToken Closing { get; }

    public void Cancel() => _closing.Cancel();

    public void Dispose() => _closing.Dispose();
}

/// <summary>Goes around a client's retries, so that closing ends those too.</summary>
public sealed class OutgoingRequestHandler(OutgoingRequests requests) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, requests.Closing);
        return await base.SendAsync(request, ending.Token);
    }
}
